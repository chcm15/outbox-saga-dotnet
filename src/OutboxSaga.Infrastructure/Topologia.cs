using OutboxSaga.Core;
using RabbitMQ.Client;

namespace OutboxSaga.Infrastructure;

/// <summary>Filas duráveis, cada uma com sua fila de mensagens mortas (DLQ) para não travar em mensagem venenosa.</summary>
public static class Topologia
{
    public static string FilaMorta(string fila) => fila + ".dlq";

    public static async Task DeclararAsync(IChannel canal, CancellationToken ct = default)
    {
        foreach (var fila in Filas.Todas)
        {
            await canal.QueueDeclareAsync(FilaMorta(fila), durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);
            await canal.QueueDeclareAsync(
                fila,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: new Dictionary<string, object?>
                {
                    ["x-dead-letter-exchange"] = "",
                    ["x-dead-letter-routing-key"] = FilaMorta(fila),
                },
                cancellationToken: ct);
        }
    }
}
