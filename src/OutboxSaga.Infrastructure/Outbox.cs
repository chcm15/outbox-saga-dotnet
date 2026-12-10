using Npgsql;
using NpgsqlTypes;
using OutboxSaga.Core;

namespace OutboxSaga.Infrastructure;

/// <summary>Escreve mensagens na outbox dentro da transação de quem chama. Nunca publica direto no broker.</summary>
public static class Outbox
{
    public static async Task AdicionarAsync(NpgsqlConnection conexao, NpgsqlTransaction transacao, IMensagem mensagem, CancellationToken ct)
    {
        var (tipo, conteudo) = CatalogoDeMensagens.Serializar(mensagem);

        await using var cmd = new NpgsqlCommand(
            "insert into outbox (id, destino, tipo, pedido_id, conteudo) values ($1, $2, $3, $4, $5)",
            conexao, transacao);
        cmd.Parameters.AddWithValue(Guid.CreateVersion7());
        cmd.Parameters.AddWithValue(Filas.Destino(mensagem));
        cmd.Parameters.AddWithValue(tipo);
        cmd.Parameters.AddWithValue(mensagem.PedidoId);
        cmd.Parameters.Add(new NpgsqlParameter { Value = conteudo, NpgsqlDbType = NpgsqlDbType.Jsonb });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public static async Task AdicionarAsync(NpgsqlConnection conexao, NpgsqlTransaction transacao, IEnumerable<IMensagem> mensagens, CancellationToken ct)
    {
        foreach (var mensagem in mensagens)
        {
            await AdicionarAsync(conexao, transacao, mensagem, ct);
        }
    }
}
