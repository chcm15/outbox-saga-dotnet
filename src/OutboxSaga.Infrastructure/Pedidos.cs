using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using OutboxSaga.Core;

namespace OutboxSaga.Infrastructure;

public sealed record PedidoView(Guid Id, string Cliente, long TotalCentavos, string Status, string? Motivo, IReadOnlyList<ItemPedido> Itens);

/// <summary>Gravação e leitura de pedidos. Cada mudança de estado e seus comandos vão na mesma transação.</summary>
public sealed class Pedidos(NpgsqlDataSource banco)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<Guid> CriarAsync(string cliente, IReadOnlyList<ItemPedido> itens, CancellationToken ct = default)
    {
        var total = NovoPedido.Validar(cliente, itens);
        var id = Guid.CreateVersion7();
        var passo = PedidoSaga.Iniciar(id, total, itens);

        await using var conexao = await banco.OpenConnectionAsync(ct);
        await using var transacao = await conexao.BeginTransactionAsync(ct);
        await InserirAsync(conexao, transacao, cliente, itens, passo, ct);
        await transacao.CommitAsync(ct);
        return id;
    }

    /// <summary>Insere o pedido e os comandos iniciais na transação recebida. Público para o teste de atomicidade.</summary>
    public static async Task InserirAsync(
        NpgsqlConnection conexao, NpgsqlTransaction transacao, string cliente, IReadOnlyList<ItemPedido> itens, Passo passo, CancellationToken ct)
    {
        await using (var cmd = new NpgsqlCommand(
            "insert into pedidos (id, cliente, itens, total_centavos, status) values ($1, $2, $3, $4, $5)", conexao, transacao))
        {
            cmd.Parameters.AddWithValue(passo.Estado.PedidoId);
            cmd.Parameters.AddWithValue(cliente);
            cmd.Parameters.Add(new NpgsqlParameter { Value = JsonSerializer.Serialize(itens, Json), NpgsqlDbType = NpgsqlDbType.Jsonb });
            cmd.Parameters.AddWithValue(passo.Estado.TotalCentavos);
            cmd.Parameters.AddWithValue(passo.Estado.Status.ToString());
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await Outbox.AdicionarAsync(conexao, transacao, passo.Comandos, ct);
    }

    /// <summary>Lê o estado da saga com trava de linha, para que duas respostas do mesmo pedido não corram juntas.</summary>
    public static async Task<EstadoSaga?> ObterParaAtualizarAsync(NpgsqlConnection conexao, NpgsqlTransaction transacao, Guid id, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            "select status, total_centavos, motivo from pedidos where id = $1 for update", conexao, transacao);
        cmd.Parameters.AddWithValue(id);
        await using var leitor = await cmd.ExecuteReaderAsync(ct);
        if (!await leitor.ReadAsync(ct))
        {
            return null;
        }

        return new EstadoSaga(
            id,
            Enum.Parse<StatusPedido>(leitor.GetString(0)),
            leitor.GetInt64(1),
            await leitor.IsDBNullAsync(2, ct) ? null : leitor.GetString(2));
    }

    public static async Task AtualizarAsync(NpgsqlConnection conexao, NpgsqlTransaction transacao, EstadoSaga estado, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            "update pedidos set status = $2, motivo = $3, atualizado_em = now() where id = $1", conexao, transacao);
        cmd.Parameters.AddWithValue(estado.PedidoId);
        cmd.Parameters.AddWithValue(estado.Status.ToString());
        cmd.Parameters.AddWithValue((object?)estado.Motivo ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<PedidoView?> ObterAsync(Guid id, CancellationToken ct = default)
    {
        await using var cmd = banco.CreateCommand(
            "select cliente, total_centavos, status, motivo, itens::text from pedidos where id = $1");
        cmd.Parameters.AddWithValue(id);
        await using var leitor = await cmd.ExecuteReaderAsync(ct);
        if (!await leitor.ReadAsync(ct))
        {
            return null;
        }

        return new PedidoView(
            id,
            leitor.GetString(0),
            leitor.GetInt64(1),
            leitor.GetString(2),
            await leitor.IsDBNullAsync(3, ct) ? null : leitor.GetString(3),
            JsonSerializer.Deserialize<List<ItemPedido>>(leitor.GetString(4), Json) ?? []);
    }
}
