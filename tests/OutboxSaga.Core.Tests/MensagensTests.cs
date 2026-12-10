using OutboxSaga.Core;

namespace OutboxSaga.Core.Tests;

public sealed class MensagensTests
{
    private static readonly Guid Pedido = Guid.Parse("0193b1a0-0000-7000-8000-000000000002");

    public static TheoryData<IMensagem, string> Rotas => new()
    {
        { new ReservarEstoque(Pedido, [new ItemPedido("CADERNO-A5", 1, 1990)]), Filas.Estoque },
        { new LiberarEstoque(Pedido), Filas.Estoque },
        { new CobrarPagamento(Pedido, 1990), Filas.Pagamento },
        { new EstoqueReservado(Pedido), Filas.Saga },
        { new EstoqueIndisponivel(Pedido, "sem saldo"), Filas.Saga },
        { new EstoqueLiberado(Pedido), Filas.Saga },
        { new PagamentoAprovado(Pedido), Filas.Saga },
        { new PagamentoRecusado(Pedido, "recusado"), Filas.Saga },
    };

    [Theory]
    [MemberData(nameof(Rotas))]
    public void Cada_mensagem_tem_destino_e_sobrevive_a_ida_e_volta(IMensagem mensagem, string fila)
    {
        Assert.Equal(fila, Filas.Destino(mensagem));

        var (tipo, conteudo) = CatalogoDeMensagens.Serializar(mensagem);
        var volta = CatalogoDeMensagens.Desserializar(tipo, conteudo);

        Assert.Equal(mensagem.GetType(), volta.GetType());
        Assert.Equal(conteudo, CatalogoDeMensagens.Serializar(volta).Conteudo);
    }

    [Fact]
    public void Tipo_desconhecido_e_rejeitado()
    {
        Assert.Throws<FormatException>(() => CatalogoDeMensagens.Desserializar("ApagarTudo", "{}"));
    }

    [Theory]
    [InlineData(500_000, true)]
    [InlineData(500_001, false)]
    public void Pagamento_simulado_recusa_acima_do_limite(long total, bool aprova)
    {
        Assert.Equal(aprova, RegraDePagamento.Aprova(total));
    }
}
