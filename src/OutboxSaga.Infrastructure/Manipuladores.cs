using Npgsql;
using OutboxSaga.Core;

namespace OutboxSaga.Infrastructure;

/// <summary>
/// Um participante da saga. Recebe a conexão e a transação abertas pelo processador, que já gravou a inbox:
/// a mudança de estado, a inbox e as respostas na outbox são confirmadas juntas ou nenhuma delas.
/// </summary>
public interface IManipulador
{
    string Nome { get; }

    string Fila { get; }

    Task ManipularAsync(NpgsqlConnection conexao, NpgsqlTransaction transacao, IMensagem mensagem, CancellationToken ct);
}

/// <summary>Serviço de estoque: reserva tudo ou nada e libera na compensação.</summary>
public sealed class ManipuladorEstoque : IManipulador
{
    public string Nome => "estoque";

    public string Fila => Filas.Estoque;

    public Task ManipularAsync(NpgsqlConnection conexao, NpgsqlTransaction transacao, IMensagem mensagem, CancellationToken ct) => mensagem switch
    {
        ReservarEstoque m => ReservarAsync(conexao, transacao, m, ct),
        LiberarEstoque m => LiberarAsync(conexao, transacao, m, ct),
        _ => throw new NotSupportedException($"Estoque não trata {mensagem.GetType().Name}."),
    };

    private static async Task ReservarAsync(NpgsqlConnection conexao, NpgsqlTransaction transacao, ReservarEstoque m, CancellationToken ct)
    {
        // Comando reenviado com outro id: a reserva já existe, responde de novo sem mexer no saldo.
        await using (var existe = new NpgsqlCommand("select exists (select 1 from reservas where pedido_id = $1)", conexao, transacao))
        {
            existe.Parameters.AddWithValue(m.PedidoId);
            if ((bool)(await existe.ExecuteScalarAsync(ct))!)
            {
                await Outbox.AdicionarAsync(conexao, transacao, new EstoqueReservado(m.PedidoId), ct);
                return;
            }
        }

        await transacao.SaveAsync("reserva", ct);

        // Ordem fixa por SKU evita deadlock entre pedidos que disputam os mesmos itens.
        foreach (var item in m.Itens.OrderBy(i => i.Sku, StringComparer.Ordinal))
        {
            await using var baixa = new NpgsqlCommand(
                "update estoque set disponivel = disponivel - $2 where sku = $1 and disponivel >= $2", conexao, transacao);
            baixa.Parameters.AddWithValue(item.Sku);
            baixa.Parameters.AddWithValue(item.Quantidade);
            if (await baixa.ExecuteNonQueryAsync(ct) == 0)
            {
                await transacao.RollbackAsync("reserva", ct);
                await Outbox.AdicionarAsync(conexao, transacao, new EstoqueIndisponivel(m.PedidoId, $"Estoque insuficiente para {item.Sku}."), ct);
                return;
            }

            await using var reserva = new NpgsqlCommand(
                "insert into reservas (pedido_id, sku, quantidade) values ($1, $2, $3)", conexao, transacao);
            reserva.Parameters.AddWithValue(m.PedidoId);
            reserva.Parameters.AddWithValue(item.Sku);
            reserva.Parameters.AddWithValue(item.Quantidade);
            await reserva.ExecuteNonQueryAsync(ct);
        }

        await transacao.ReleaseAsync("reserva", ct);
        await Outbox.AdicionarAsync(conexao, transacao, new EstoqueReservado(m.PedidoId), ct);
    }

    private static async Task LiberarAsync(NpgsqlConnection conexao, NpgsqlTransaction transacao, LiberarEstoque m, CancellationToken ct)
    {
        // Devolve o saldo e apaga as reservas num só comando. Sem reserva, não faz nada e responde igual.
        await using var cmd = new NpgsqlCommand(
            """
            with liberadas as (delete from reservas where pedido_id = $1 returning sku, quantidade)
            update estoque e set disponivel = e.disponivel + l.quantidade
            from liberadas l where e.sku = l.sku
            """, conexao, transacao);
        cmd.Parameters.AddWithValue(m.PedidoId);
        await cmd.ExecuteNonQueryAsync(ct);

        await Outbox.AdicionarAsync(conexao, transacao, new EstoqueLiberado(m.PedidoId), ct);
    }
}

/// <summary>Serviço de pagamento simulado: uma cobrança por pedido, decisão pela regra do núcleo.</summary>
public sealed class ManipuladorPagamento : IManipulador
{
    public string Nome => "pagamento";

    public string Fila => Filas.Pagamento;

    public async Task ManipularAsync(NpgsqlConnection conexao, NpgsqlTransaction transacao, IMensagem mensagem, CancellationToken ct)
    {
        if (mensagem is not CobrarPagamento m)
        {
            throw new NotSupportedException($"Pagamento não trata {mensagem.GetType().Name}.");
        }

        var status = RegraDePagamento.Aprova(m.TotalCentavos) ? "Aprovado" : "Recusado";

        // Se o pedido já foi cobrado, vale a decisão gravada: cobrança nunca acontece duas vezes.
        await using var cmd = new NpgsqlCommand(
            """
            insert into pagamentos (pedido_id, status, total_centavos) values ($1, $2, $3)
            on conflict (pedido_id) do update set pedido_id = excluded.pedido_id
            returning status
            """, conexao, transacao);
        cmd.Parameters.AddWithValue(m.PedidoId);
        cmd.Parameters.AddWithValue(status);
        cmd.Parameters.AddWithValue(m.TotalCentavos);
        var gravado = (string)(await cmd.ExecuteScalarAsync(ct))!;

        IMensagem resposta = gravado == "Aprovado"
            ? new PagamentoAprovado(m.PedidoId)
            : new PagamentoRecusado(m.PedidoId, "Pagamento recusado pelo gateway simulado.");
        await Outbox.AdicionarAsync(conexao, transacao, resposta, ct);
    }
}

/// <summary>Orquestrador: aplica a resposta à saga e grava o novo estado com os próximos comandos.</summary>
public sealed class ManipuladorSaga : IManipulador
{
    public string Nome => "saga";

    public string Fila => Filas.Saga;

    public async Task ManipularAsync(NpgsqlConnection conexao, NpgsqlTransaction transacao, IMensagem mensagem, CancellationToken ct)
    {
        var estado = await Pedidos.ObterParaAtualizarAsync(conexao, transacao, mensagem.PedidoId, ct)
            ?? throw new InvalidOperationException($"Pedido {mensagem.PedidoId} não existe.");

        var passo = PedidoSaga.Reagir(estado, mensagem);
        if (!passo.Mudou)
        {
            return;
        }

        await Pedidos.AtualizarAsync(conexao, transacao, passo.Estado, ct);
        await Outbox.AdicionarAsync(conexao, transacao, passo.Comandos, ct);
    }
}
