namespace OutboxSaga.Core;

/// <summary>Item de um pedido. Preço em centavos para a soma ser exata.</summary>
public sealed record ItemPedido(string Sku, int Quantidade, long PrecoCentavos);

/// <summary>Toda mensagem da saga pertence a um pedido.</summary>
public interface IMensagem
{
    Guid PedidoId { get; }
}

// Comandos enviados pela saga aos participantes.
public sealed record ReservarEstoque(Guid PedidoId, IReadOnlyList<ItemPedido> Itens) : IMensagem;

public sealed record LiberarEstoque(Guid PedidoId) : IMensagem;

public sealed record CobrarPagamento(Guid PedidoId, long TotalCentavos) : IMensagem;

// Respostas dos participantes para a saga.
public sealed record EstoqueReservado(Guid PedidoId) : IMensagem;

public sealed record EstoqueIndisponivel(Guid PedidoId, string Motivo) : IMensagem;

public sealed record EstoqueLiberado(Guid PedidoId) : IMensagem;

public sealed record PagamentoAprovado(Guid PedidoId) : IMensagem;

public sealed record PagamentoRecusado(Guid PedidoId, string Motivo) : IMensagem;
