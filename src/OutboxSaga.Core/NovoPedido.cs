namespace OutboxSaga.Core;

public sealed class PedidoInvalidoException(string mensagem) : Exception(mensagem);

/// <summary>Regras de entrada de um pedido novo.</summary>
public static class NovoPedido
{
    public const int MaximoDeItens = 10;

    public static long Validar(string cliente, IReadOnlyList<ItemPedido> itens)
    {
        if (string.IsNullOrWhiteSpace(cliente))
        {
            throw new PedidoInvalidoException("Informe o cliente.");
        }

        if (itens.Count is 0 or > MaximoDeItens)
        {
            throw new PedidoInvalidoException($"O pedido precisa ter de 1 a {MaximoDeItens} itens.");
        }

        if (itens.Select(i => i.Sku).Distinct(StringComparer.Ordinal).Count() != itens.Count)
        {
            throw new PedidoInvalidoException("SKU repetido no pedido.");
        }

        foreach (var item in itens)
        {
            if (string.IsNullOrWhiteSpace(item.Sku))
            {
                throw new PedidoInvalidoException("Item sem SKU.");
            }

            if (item.Quantidade is < 1 or > 99)
            {
                throw new PedidoInvalidoException($"Quantidade fora de 1 a 99 no item {item.Sku}.");
            }

            if (item.PrecoCentavos <= 0)
            {
                throw new PedidoInvalidoException($"Preço precisa ser positivo no item {item.Sku}.");
            }
        }

        return itens.Sum(i => i.PrecoCentavos * i.Quantidade);
    }
}
