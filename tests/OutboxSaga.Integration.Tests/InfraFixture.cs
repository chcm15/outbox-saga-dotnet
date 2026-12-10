using Npgsql;
using OutboxSaga.Infrastructure;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace OutboxSaga.Integration.Tests;

/// <summary>PostgreSQL e RabbitMQ descartáveis para toda a coleção, com o esquema criado.</summary>
public sealed class InfraFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _postgres;
    private RabbitMqContainer? _rabbit;
    private NpgsqlDataSource? _banco;

    public NpgsqlDataSource Banco => _banco ?? throw new InvalidOperationException("Containers não iniciados.");

    public Uri Rabbit => new(_rabbit?.GetConnectionString() ?? throw new InvalidOperationException("Containers não iniciados."));

    public async ValueTask InitializeAsync()
    {
        if (!DockerAvailability.ShouldRun)
        {
            return;
        }

        _postgres = new PostgreSqlBuilder("postgres:18-alpine").Build();
        _rabbit = new RabbitMqBuilder("rabbitmq:4-alpine").Build();
        await Task.WhenAll(_postgres.StartAsync(), _rabbit.StartAsync());

        _banco = NpgsqlDataSource.Create(_postgres.GetConnectionString());
        await Esquema.CriarAsync(_banco);
    }

    public async ValueTask DisposeAsync()
    {
        if (_banco is not null)
        {
            await _banco.DisposeAsync();
        }

        if (_postgres is not null)
        {
            await _postgres.DisposeAsync();
        }

        if (_rabbit is not null)
        {
            await _rabbit.DisposeAsync();
        }
    }
}

[CollectionDefinition(Name)]
public sealed class InfraCollection : ICollectionFixture<InfraFixture>
{
    public const string Name = "PostgreSQL e RabbitMQ";
}
