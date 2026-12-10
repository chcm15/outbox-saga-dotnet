using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using OutboxSaga.Core;
using OutboxSaga.Infrastructure;
using RabbitMQ.Client;

namespace OutboxSaga.Integration.Tests;

[Collection(InfraCollection.Name)]
public sealed class OutboxTests(InfraFixture infra)
{
    [DockerFact]
    public async Task Pedido_e_comando_na_outbox_sao_gravados_juntos_ou_nenhum()
    {
        var itens = new[] { new ItemPedido("CANECA-300", 1, 4590) };
        var desfeito = PedidoSaga.Iniciar(Guid.CreateVersion7(), 4590, itens);
        var confirmado = PedidoSaga.Iniciar(Guid.CreateVersion7(), 4590, itens);

        await using (var conexao = await infra.Banco.OpenConnectionAsync())
        {
            await using (var tx = await conexao.BeginTransactionAsync())
            {
                await Pedidos.InserirAsync(conexao, tx, "cliente-001", itens, desfeito, default);
                await tx.RollbackAsync(); // simula falha antes do commit
            }

            await using (var tx = await conexao.BeginTransactionAsync())
            {
                await Pedidos.InserirAsync(conexao, tx, "cliente-001", itens, confirmado, default);
                await tx.CommitAsync();
            }
        }

        Assert.Equal(0L, await Apoio.EscalarAsync<long>(infra.Banco, "select count(*) from pedidos where id = $1", desfeito.Estado.PedidoId));
        Assert.Equal(0L, await Apoio.EscalarAsync<long>(infra.Banco, "select count(*) from outbox where pedido_id = $1", desfeito.Estado.PedidoId));
        Assert.Equal(1L, await Apoio.EscalarAsync<long>(infra.Banco, "select count(*) from pedidos where id = $1", confirmado.Estado.PedidoId));
        Assert.Equal("ReservarEstoque", await Apoio.EscalarAsync<string>(infra.Banco, "select tipo from outbox where pedido_id = $1", confirmado.Estado.PedidoId));
    }

    [DockerFact]
    public async Task Relay_publica_com_confirmacao_e_marca_a_linha()
    {
        var id = await new Pedidos(infra.Banco).CriarAsync("cliente-002", [new("CADERNO-A5", 1, 1990)]);
        var outboxId = await Apoio.EscalarAsync<Guid>(infra.Banco, "select id from outbox where pedido_id = $1", id);

        await using var conexao = await new ConnectionFactory { Uri = infra.Rabbit }.CreateConnectionAsync();
        await using var canal = await conexao.CreateChannelAsync(new CreateChannelOptions(true, true));
        await Topologia.DeclararAsync(canal);

        var relay = new OutboxRelay(infra.Banco, canal, NullLogger<OutboxRelay>.Instance);
        while (await relay.PublicarLoteAsync() > 0)
        {
        }

        Assert.True(await Apoio.EscalarAsync<bool>(infra.Banco, "select publicado_em is not null from outbox where id = $1", outboxId));

        // A fila pode ter mensagens de outros testes: procura pela nossa.
        BasicGetResult? achada = null;
        while (await canal.BasicGetAsync(Filas.Estoque, autoAck: true) is { } entrega)
        {
            if (entrega.BasicProperties.MessageId == outboxId.ToString())
            {
                achada = entrega;
                break;
            }
        }

        Assert.NotNull(achada);
        Assert.Equal("ReservarEstoque", achada.BasicProperties.Type);
        var mensagem = Assert.IsType<ReservarEstoque>(CatalogoDeMensagens.Desserializar("ReservarEstoque", Encoding.UTF8.GetString(achada.Body.Span)));
        Assert.Equal(id, mensagem.PedidoId);
    }

    [DockerFact]
    public async Task Mensagem_sem_rota_fica_pendente_e_conta_tentativa()
    {
        var pedido = Guid.CreateVersion7();
        var linha = Guid.CreateVersion7();
        await using (var cmd = infra.Banco.CreateCommand(
            "insert into outbox (id, destino, tipo, pedido_id, conteudo) values ($1, 'fila.inexistente', 'LiberarEstoque', $2, $3::jsonb)"))
        {
            cmd.Parameters.AddWithValue(linha);
            cmd.Parameters.AddWithValue(pedido);
            cmd.Parameters.AddWithValue($$"""{"pedidoId":"{{pedido}}"}""");
            await cmd.ExecuteNonQueryAsync();
        }

        try
        {
            await using var conexao = await new ConnectionFactory { Uri = infra.Rabbit }.CreateConnectionAsync();
            await using var canal = await conexao.CreateChannelAsync(new CreateChannelOptions(true, true));
            await Topologia.DeclararAsync(canal);

            await new OutboxRelay(infra.Banco, canal, NullLogger<OutboxRelay>.Instance).PublicarLoteAsync();

            Assert.True(await Apoio.EscalarAsync<bool>(infra.Banco, "select publicado_em is null from outbox where id = $1", linha));
            Assert.Equal(1, await Apoio.EscalarAsync<int>(infra.Banco, "select tentativas from outbox where id = $1", linha));
        }
        finally
        {
            await using var limpa = infra.Banco.CreateCommand("delete from outbox where id = $1");
            limpa.Parameters.AddWithValue(linha);
            await limpa.ExecuteNonQueryAsync();
        }
    }

    [DockerFact]
    public async Task Entrega_repetida_nao_repete_o_efeito()
    {
        var sku = await Apoio.NovoSkuAsync(infra.Banco, 10);
        var processador = new ProcessadorDeMensagens(infra.Banco);
        var mensagemId = Guid.CreateVersion7();
        var comando = new ReservarEstoque(Guid.CreateVersion7(), [new ItemPedido(sku, 3, 1000)]);

        var primeira = await processador.ProcessarAsync(new ManipuladorEstoque(), mensagemId, comando);
        var segunda = await processador.ProcessarAsync(new ManipuladorEstoque(), mensagemId, comando);

        Assert.Equal(ResultadoProcessamento.Processada, primeira);
        Assert.Equal(ResultadoProcessamento.Duplicada, segunda);
        Assert.Equal(7, await Apoio.SaldoAsync(infra.Banco, sku));
        Assert.Equal(1L, await Apoio.EscalarAsync<long>(infra.Banco, "select count(*) from outbox where pedido_id = $1", comando.PedidoId));
    }

    [DockerFact]
    public async Task Reserva_e_tudo_ou_nada()
    {
        var comSaldo = await Apoio.NovoSkuAsync(infra.Banco, 10);
        var semSaldo = await Apoio.NovoSkuAsync(infra.Banco, 1);
        var comando = new ReservarEstoque(Guid.CreateVersion7(), [new ItemPedido(comSaldo, 2, 1000), new ItemPedido(semSaldo, 5, 1000)]);

        await new ProcessadorDeMensagens(infra.Banco).ProcessarAsync(new ManipuladorEstoque(), Guid.CreateVersion7(), comando);

        Assert.Equal(10, await Apoio.SaldoAsync(infra.Banco, comSaldo));
        Assert.Equal(1, await Apoio.SaldoAsync(infra.Banco, semSaldo));
        Assert.Equal("EstoqueIndisponivel", await Apoio.EscalarAsync<string>(infra.Banco, "select tipo from outbox where pedido_id = $1", comando.PedidoId));
    }
}
