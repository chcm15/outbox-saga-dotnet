using Npgsql;
using OutboxSaga.Core;
using OutboxSaga.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

var conexaoBanco = builder.Configuration.GetConnectionString("Pedidos")
    ?? throw new InvalidOperationException("Defina ConnectionStrings__Pedidos (veja o README).");
var conexaoRabbit = builder.Configuration.GetConnectionString("Rabbit")
    ?? throw new InvalidOperationException("Defina ConnectionStrings__Rabbit (veja o README).");

builder.Services.AddOpenApi();
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(conexaoBanco));
builder.Services.AddSingleton<Pedidos>();
builder.Services.AddSingleton(sp => new SagaRuntime(sp.GetRequiredService<NpgsqlDataSource>(), new Uri(conexaoRabbit), sp.GetRequiredService<ILoggerFactory>()));
builder.Services.AddHostedService<SagaHostedService>();

var app = builder.Build();

app.MapOpenApi();

app.MapPost("/pedidos", async (NovoPedidoRequest pedido, Pedidos pedidos, CancellationToken ct) =>
{
    try
    {
        var id = await pedidos.CriarAsync(pedido.Cliente, pedido.Itens, ct);
        return Results.Accepted($"/pedidos/{id}", new { id, status = StatusPedido.AguardandoEstoque.ToString() });
    }
    catch (PedidoInvalidoException ex)
    {
        return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
    }
});

app.MapGet("/pedidos/{id:guid}", async (Guid id, Pedidos pedidos, CancellationToken ct) =>
    await pedidos.ObterAsync(id, ct) is { } pedido ? Results.Ok(pedido) : Results.NotFound());

app.Run();

internal sealed record NovoPedidoRequest(string Cliente, IReadOnlyList<ItemPedido> Itens);

/// <summary>Cria o esquema, semeia o estoque fictício e liga relay e consumidores junto com a API.</summary>
internal sealed class SagaHostedService(NpgsqlDataSource banco, SagaRuntime runtime) : IHostedService
{
    private static readonly Dictionary<string, int> EstoqueInicial = new()
    {
        ["CANECA-300"] = 50,
        ["CAMISETA-M"] = 20,
        ["CADERNO-A5"] = 5,
    };

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await Esquema.CriarAsync(banco, cancellationToken);
        await Esquema.SemearEstoqueAsync(banco, EstoqueInicial, cancellationToken);
        await runtime.IniciarAsync(cancellationToken);
    }

    public async Task StopAsync(CancellationToken cancellationToken) => await runtime.DisposeAsync();
}
