using System.Text;
using Microsoft.Extensions.Logging;
using Npgsql;
using RabbitMQ.Client;

namespace OutboxSaga.Infrastructure;

/// <summary>
/// Lê a outbox em lotes, publica no RabbitMQ com confirmação do broker e só então marca como publicado.
/// FOR UPDATE SKIP LOCKED deixa rodar mais de uma instância do relay sem publicar a mesma linha em paralelo.
/// Se o processo cair entre publicar e marcar, a linha é publicada de novo: entrega pelo menos uma vez,
/// e a inbox de quem consome descarta a repetição.
/// </summary>
public sealed class OutboxRelay(NpgsqlDataSource banco, IChannel canal, ILogger<OutboxRelay> log)
{
    public const int MaximoDeTentativas = 10;

    /// <summary>Publica até <paramref name="tamanhoDoLote"/> mensagens. Devolve quantas foram confirmadas.</summary>
    public async Task<int> PublicarLoteAsync(int tamanhoDoLote = 50, CancellationToken ct = default)
    {
        await using var conexao = await banco.OpenConnectionAsync(ct);
        await using var transacao = await conexao.BeginTransactionAsync(ct);

        var pendentes = new List<(Guid Id, string Destino, string Tipo, Guid PedidoId, string Conteudo)>();
        await using (var cmd = new NpgsqlCommand(
            """
            select id, destino, tipo, pedido_id, conteudo::text
            from outbox
            where publicado_em is null and tentativas < $1
            order by criado_em
            limit $2
            for update skip locked
            """, conexao, transacao))
        {
            cmd.Parameters.AddWithValue(MaximoDeTentativas);
            cmd.Parameters.AddWithValue(tamanhoDoLote);
            await using var leitor = await cmd.ExecuteReaderAsync(ct);
            while (await leitor.ReadAsync(ct))
            {
                pendentes.Add((leitor.GetGuid(0), leitor.GetString(1), leitor.GetString(2), leitor.GetGuid(3), leitor.GetString(4)));
            }
        }

        var publicadas = new List<Guid>();
        foreach (var m in pendentes)
        {
            var propriedades = new BasicProperties
            {
                MessageId = m.Id.ToString(),
                Type = m.Tipo,
                CorrelationId = m.PedidoId.ToString(),
                ContentType = "application/json",
                DeliveryMode = DeliveryModes.Persistent,
            };

            try
            {
                // Com confirmação ativada, o await só termina depois do ack do broker; nack ou mensagem sem rota lança exceção.
                await canal.BasicPublishAsync("", m.Destino, mandatory: true, propriedades, Encoding.UTF8.GetBytes(m.Conteudo), ct);
                publicadas.Add(m.Id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Falha ao publicar a mensagem {MensagemId} ({Tipo}) para {Destino}.", m.Id, m.Tipo, m.Destino);
                await using var falha = new NpgsqlCommand(
                    "update outbox set tentativas = tentativas + 1, ultimo_erro = $2 where id = $1", conexao, transacao);
                falha.Parameters.AddWithValue(m.Id);
                falha.Parameters.AddWithValue(ex.GetType().Name + ": " + ex.Message);
                await falha.ExecuteNonQueryAsync(ct);
            }
        }

        if (publicadas.Count > 0)
        {
            await using var marca = new NpgsqlCommand("update outbox set publicado_em = now() where id = any($1)", conexao, transacao);
            marca.Parameters.AddWithValue(publicadas.ToArray());
            await marca.ExecuteNonQueryAsync(ct);
        }

        await transacao.CommitAsync(ct);
        return publicadas.Count;
    }
}
