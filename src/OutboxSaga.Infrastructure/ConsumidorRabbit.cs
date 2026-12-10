using System.Text;
using Microsoft.Extensions.Logging;
using OutboxSaga.Core;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace OutboxSaga.Infrastructure;

/// <summary>
/// Consome uma fila com ack manual. Confirma (ack) só depois do commit no banco.
/// Erro de processamento vai para a DLQ em vez de voltar para a fila e girar sem fim.
/// </summary>
public sealed class ConsumidorRabbit(IChannel canal, IManipulador manipulador, ProcessadorDeMensagens processador, ILogger<ConsumidorRabbit> log)
{
    public async Task IniciarAsync(CancellationToken ct = default)
    {
        await canal.BasicQosAsync(prefetchSize: 0, prefetchCount: 10, global: false, ct);

        var consumidor = new AsyncEventingBasicConsumer(canal);
        consumidor.ReceivedAsync += AoReceberAsync;
        await canal.BasicConsumeAsync(manipulador.Fila, autoAck: false, consumidor, ct);
    }

    private async Task AoReceberAsync(object remetente, BasicDeliverEventArgs entrega)
    {
        var ct = entrega.CancellationToken;
        try
        {
            if (!Guid.TryParse(entrega.BasicProperties.MessageId, out var mensagemId) || entrega.BasicProperties.Type is not { } tipo)
            {
                throw new FormatException("Mensagem sem MessageId ou Type.");
            }

            var mensagem = CatalogoDeMensagens.Desserializar(tipo, Encoding.UTF8.GetString(entrega.Body.Span));
            var resultado = await processador.ProcessarAsync(manipulador, mensagemId, mensagem, ct);
            if (resultado == ResultadoProcessamento.Duplicada)
            {
                log.LogInformation("Mensagem {MensagemId} já processada por {Consumidor}; descartada.", mensagemId, manipulador.Nome);
            }

            await canal.BasicAckAsync(entrega.DeliveryTag, multiple: false, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Falha ao processar a entrega {Tag} em {Fila}; enviada para a DLQ.", entrega.DeliveryTag, manipulador.Fila);
            await canal.BasicNackAsync(entrega.DeliveryTag, multiple: false, requeue: false, ct);
        }
    }
}
