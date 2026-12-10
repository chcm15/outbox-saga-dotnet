using OutboxSaga.Core;

namespace OutboxSaga.Core.Tests;

public sealed class PedidoSagaTests
{
    private static readonly Guid Pedido = Guid.Parse("0193b1a0-0000-7000-8000-000000000001");
    private static readonly ItemPedido[] Itens = [new("CANECA-300", 2, 4590)];

    private static EstadoSaga Em(StatusPedido status) => new(Pedido, status, 9180);

    [Fact]
    public void Iniciar_aguarda_estoque_e_pede_reserva()
    {
        var passo = PedidoSaga.Iniciar(Pedido, 9180, Itens);

        Assert.Equal(StatusPedido.AguardandoEstoque, passo.Estado.Status);
        var comando = Assert.IsType<ReservarEstoque>(Assert.Single(passo.Comandos));
        Assert.Equal(Itens, comando.Itens);
    }

    [Fact]
    public void Estoque_reservado_pede_cobranca_do_total()
    {
        var passo = PedidoSaga.Reagir(Em(StatusPedido.AguardandoEstoque), new EstoqueReservado(Pedido));

        Assert.Equal(StatusPedido.AguardandoPagamento, passo.Estado.Status);
        var cobranca = Assert.IsType<CobrarPagamento>(Assert.Single(passo.Comandos));
        Assert.Equal(9180, cobranca.TotalCentavos);
    }

    [Fact]
    public void Estoque_indisponivel_cancela_sem_compensar()
    {
        var passo = PedidoSaga.Reagir(Em(StatusPedido.AguardandoEstoque), new EstoqueIndisponivel(Pedido, "sem saldo"));

        Assert.Equal(StatusPedido.Cancelado, passo.Estado.Status);
        Assert.Equal("sem saldo", passo.Estado.Motivo);
        Assert.Empty(passo.Comandos);
    }

    [Fact]
    public void Pagamento_aprovado_confirma()
    {
        var passo = PedidoSaga.Reagir(Em(StatusPedido.AguardandoPagamento), new PagamentoAprovado(Pedido));

        Assert.Equal(StatusPedido.Confirmado, passo.Estado.Status);
        Assert.True(passo.Estado.Finalizada);
        Assert.Empty(passo.Comandos);
    }

    [Fact]
    public void Pagamento_recusado_compensa_liberando_estoque()
    {
        var passo = PedidoSaga.Reagir(Em(StatusPedido.AguardandoPagamento), new PagamentoRecusado(Pedido, "recusado"));

        Assert.Equal(StatusPedido.Compensando, passo.Estado.Status);
        Assert.IsType<LiberarEstoque>(Assert.Single(passo.Comandos));
    }

    [Fact]
    public void Estoque_liberado_termina_cancelado_mantendo_o_motivo()
    {
        var estado = Em(StatusPedido.Compensando) with { Motivo = "recusado" };

        var passo = PedidoSaga.Reagir(estado, new EstoqueLiberado(Pedido));

        Assert.Equal(StatusPedido.Cancelado, passo.Estado.Status);
        Assert.Equal("recusado", passo.Estado.Motivo);
    }

    public static TheoryData<StatusPedido, IMensagem> RespostasForaDeOrdem => new()
    {
        { StatusPedido.AguardandoEstoque, new PagamentoAprovado(Pedido) },
        { StatusPedido.AguardandoPagamento, new EstoqueReservado(Pedido) },
        { StatusPedido.Compensando, new PagamentoAprovado(Pedido) },
        { StatusPedido.Confirmado, new PagamentoRecusado(Pedido, "tarde") },
        { StatusPedido.Confirmado, new PagamentoAprovado(Pedido) },
        { StatusPedido.Cancelado, new EstoqueReservado(Pedido) },
        { StatusPedido.Cancelado, new EstoqueLiberado(Pedido) },
    };

    [Theory]
    [MemberData(nameof(RespostasForaDeOrdem))]
    public void Resposta_fora_de_ordem_ou_repetida_nao_muda_nada(StatusPedido status, IMensagem resposta)
    {
        var estado = Em(status);

        var passo = PedidoSaga.Reagir(estado, resposta);

        Assert.False(passo.Mudou);
        Assert.Same(estado, passo.Estado);
        Assert.Empty(passo.Comandos);
    }

    [Fact]
    public void Resposta_de_outro_pedido_e_erro()
    {
        Assert.Throws<ArgumentException>(() => PedidoSaga.Reagir(Em(StatusPedido.AguardandoEstoque), new EstoqueReservado(Guid.NewGuid())));
    }
}
