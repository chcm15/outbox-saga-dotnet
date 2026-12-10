using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using RabbitMQ.Client;

namespace OutboxSaga.Infrastructure;

/// <summary>
/// Liga as peças: um relay da outbox e um consumidor por fila. Na vida real estoque, pagamento e orquestrador
/// seriam processos separados; aqui rodam no mesmo processo para o estudo caber num comando.
/// </summary>
public sealed class SagaRuntime(NpgsqlDataSource banco, Uri rabbit, ILoggerFactory? logs = null) : IAsyncDisposable
{
    private readonly ILoggerFactory _logs = logs ?? NullLoggerFactory.Instance;
    private readonly CancellationTokenSource _parar = new();
    private IConnection? _conexao;
    private Task? _laco;

    public TimeSpan IntervaloDoRelay { get; init; } = TimeSpan.FromMilliseconds(200);

    public async Task IniciarAsync(CancellationToken ct = default)
    {
        _conexao = await new ConnectionFactory { Uri = rabbit, ClientProvidedName = "outbox-saga" }.CreateConnectionAsync(ct);

        await using (var topologia = await _conexao.CreateChannelAsync(cancellationToken: ct))
        {
            await Topologia.DeclararAsync(topologia, ct);
        }

        var processador = new ProcessadorDeMensagens(banco);
        IManipulador[] manipuladores = [new ManipuladorEstoque(), new ManipuladorPagamento(), new ManipuladorSaga()];
        foreach (var manipulador in manipuladores)
        {
            var canal = await _conexao.CreateChannelAsync(cancellationToken: ct);
            await new ConsumidorRabbit(canal, manipulador, processador, _logs.CreateLogger<ConsumidorRabbit>()).IniciarAsync(ct);
        }

        var canalDoRelay = await _conexao.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), ct);
        var relay = new OutboxRelay(banco, canalDoRelay, _logs.CreateLogger<OutboxRelay>());
        _laco = RodarRelayAsync(relay, _parar.Token);
    }

    private async Task RodarRelayAsync(OutboxRelay relay, CancellationToken ct)
    {
        var log = _logs.CreateLogger<SagaRuntime>();
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // Lote cheio: tenta de novo na hora. Lote vazio: espera o intervalo.
                if (await relay.PublicarLoteAsync(ct: ct) == 0)
                {
                    await Task.Delay(IntervaloDoRelay, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Erro no relay da outbox; nova tentativa em seguida.");
                await Task.Delay(TimeSpan.FromSeconds(1), ct).ContinueWith(_ => { }, TaskScheduler.Default);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _parar.CancelAsync();
        if (_laco is not null)
        {
            await _laco;
        }

        if (_conexao is not null)
        {
            await _conexao.CloseAsync();
            await _conexao.DisposeAsync();
        }

        _parar.Dispose();
    }
}
