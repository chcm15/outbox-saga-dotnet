using OutboxSaga.Core;
using OutboxSaga.Infrastructure;

namespace OutboxSaga.Integration.Tests;

/// <summary>Pedido entra pela API de domínio e atravessa outbox, RabbitMQ, inbox e saga de verdade.</summary>
[Collection(InfraCollection.Name)]
public sealed class SagaPontaAPontaTests(InfraFixture infra)
{
    [DockerFact]
    public async Task Pedido_com_estoque_e_pagamento_aprovado_termina_confirmado()
    {
        var sku = await Apoio.NovoSkuAsync(infra.Banco, 10);
        var pedidos = new Pedidos(infra.Banco);
        await using var runtime = new SagaRuntime(infra.Banco, infra.Rabbit);
        await runtime.IniciarAsync();

        var id = await pedidos.CriarAsync("cliente-010", [new ItemPedido(sku, 2, 4590)]);
        var fim = await Apoio.AguardarFimAsync(pedidos, id);

        Assert.Equal("Confirmado", fim.Status);
        Assert.Equal(8, await Apoio.SaldoAsync(infra.Banco, sku));
        Assert.Equal("Aprovado", await Apoio.EscalarAsync<string>(infra.Banco, "select status from pagamentos where pedido_id = $1", id));
    }

    [DockerFact]
    public async Task Pagamento_recusado_compensa_e_devolve_o_estoque()
    {
        var sku = await Apoio.NovoSkuAsync(infra.Banco, 10);
        var pedidos = new Pedidos(infra.Banco);
        await using var runtime = new SagaRuntime(infra.Banco, infra.Rabbit);
        await runtime.IniciarAsync();

        // Acima do limite do gateway simulado: o estoque é reservado, a cobrança é recusada e a saga compensa.
        var id = await pedidos.CriarAsync("cliente-011", [new ItemPedido(sku, 3, RegraDePagamento.LimiteCentavos)]);
        var fim = await Apoio.AguardarFimAsync(pedidos, id);

        Assert.Equal("Cancelado", fim.Status);
        Assert.Contains("recusado", fim.Motivo);
        Assert.Equal(10, await Apoio.SaldoAsync(infra.Banco, sku));
        Assert.Equal(0L, await Apoio.EscalarAsync<long>(infra.Banco, "select count(*) from reservas where pedido_id = $1", id));
        Assert.Equal(1L, await Apoio.EscalarAsync<long>(infra.Banco, "select count(*) from outbox where pedido_id = $1 and tipo = 'LiberarEstoque'", id));
    }

    [DockerFact]
    public async Task Estoque_insuficiente_cancela_sem_cobrar()
    {
        var sku = await Apoio.NovoSkuAsync(infra.Banco, 1);
        var pedidos = new Pedidos(infra.Banco);
        await using var runtime = new SagaRuntime(infra.Banco, infra.Rabbit);
        await runtime.IniciarAsync();

        var id = await pedidos.CriarAsync("cliente-012", [new ItemPedido(sku, 2, 1990)]);
        var fim = await Apoio.AguardarFimAsync(pedidos, id);

        Assert.Equal("Cancelado", fim.Status);
        Assert.Contains(sku, fim.Motivo);
        Assert.Equal(1, await Apoio.SaldoAsync(infra.Banco, sku));
        Assert.Equal(0L, await Apoio.EscalarAsync<long>(infra.Banco, "select count(*) from pagamentos where pedido_id = $1", id));
    }

    [DockerFact]
    public async Task Varios_pedidos_disputando_o_mesmo_saldo_nunca_vendem_alem_do_estoque()
    {
        var sku = await Apoio.NovoSkuAsync(infra.Banco, 5);
        var pedidos = new Pedidos(infra.Banco);
        await using var runtime = new SagaRuntime(infra.Banco, infra.Rabbit);
        await runtime.IniciarAsync();

        var ids = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => pedidos.CriarAsync($"cliente-{i:000}", [new ItemPedido(sku, 1, 990)])));
        var fins = await Task.WhenAll(ids.Select(id => Apoio.AguardarFimAsync(pedidos, id, TimeSpan.FromSeconds(60))));

        Assert.Equal(5, fins.Count(f => f.Status == "Confirmado"));
        Assert.Equal(3, fins.Count(f => f.Status == "Cancelado"));
        Assert.Equal(0, await Apoio.SaldoAsync(infra.Banco, sku));
    }
}
