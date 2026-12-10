using Npgsql;
using OutboxSaga.Core;

namespace OutboxSaga.Infrastructure;

public enum ResultadoProcessamento
{
    Processada,
    Duplicada,
}

/// <summary>
/// Padrão inbox: registra o id da mensagem e aplica o efeito na mesma transação.
/// Reentrega do broker (entrega pelo menos uma vez) vira efeito exatamente uma vez no banco.
/// </summary>
public sealed class ProcessadorDeMensagens(NpgsqlDataSource banco)
{
    public async Task<ResultadoProcessamento> ProcessarAsync(IManipulador manipulador, Guid mensagemId, IMensagem mensagem, CancellationToken ct = default)
    {
        await using var conexao = await banco.OpenConnectionAsync(ct);
        await using var transacao = await conexao.BeginTransactionAsync(ct);

        await using (var inbox = new NpgsqlCommand(
            "insert into inbox (mensagem_id, consumidor) values ($1, $2) on conflict do nothing", conexao, transacao))
        {
            inbox.Parameters.AddWithValue(mensagemId);
            inbox.Parameters.AddWithValue(manipulador.Nome);
            if (await inbox.ExecuteNonQueryAsync(ct) == 0)
            {
                await transacao.RollbackAsync(ct);
                return ResultadoProcessamento.Duplicada;
            }
        }

        await manipulador.ManipularAsync(conexao, transacao, mensagem, ct);
        await transacao.CommitAsync(ct);
        return ResultadoProcessamento.Processada;
    }
}
