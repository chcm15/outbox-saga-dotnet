using OutboxSaga.Core;

namespace OutboxSaga.Core.Tests;

public sealed class NovoPedidoTests
{
    [Fact]
    public void Total_e_a_soma_exata_em_centavos()
    {
        var total = NovoPedido.Validar("cliente-001", [new("CANECA-300", 3, 4590), new("CADERNO-A5", 1, 1990)]);

        Assert.Equal(15760, total);
    }

    public static TheoryData<string, ItemPedido[]> Invalidos => new()
    {
        { "", [new("CANECA-300", 1, 100)] },
        { "cliente-001", [] },
        { "cliente-001", [new("CANECA-300", 0, 100)] },
        { "cliente-001", [new("CANECA-300", 100, 100)] },
        { "cliente-001", [new("CANECA-300", 1, 0)] },
        { "cliente-001", [new(" ", 1, 100)] },
        { "cliente-001", [new("CANECA-300", 1, 100), new("CANECA-300", 2, 100)] },
        { "cliente-001", Enumerable.Range(1, 11).Select(i => new ItemPedido($"SKU-{i}", 1, 100)).ToArray() },
    };

    [Theory]
    [MemberData(nameof(Invalidos))]
    public void Entrada_invalida_e_rejeitada(string cliente, ItemPedido[] itens)
    {
        Assert.Throws<PedidoInvalidoException>(() => NovoPedido.Validar(cliente, itens));
    }
}
