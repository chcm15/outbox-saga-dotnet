namespace OutboxSaga.Core;

public enum StatusPedido
{
    AguardandoEstoque,
    AguardandoPagamento,
    Compensando,
    Confirmado,
    Cancelado,
}

/// <summary>Estado da saga. O pedido é a própria instância da saga: uma linha, um estado.</summary>
public sealed record EstadoSaga(Guid PedidoId, StatusPedido Status, long TotalCentavos, string? Motivo = null)
{
    public bool Finalizada => Status is StatusPedido.Confirmado or StatusPedido.Cancelado;
}

/// <summary>Resultado de um passo: o novo estado e os comandos que devem sair pela outbox.</summary>
public sealed record Passo(EstadoSaga Estado, IReadOnlyList<IMensagem> Comandos, bool Mudou)
{
    public static Passo SemMudanca(EstadoSaga estado) => new(estado, [], false);
}

/// <summary>
/// Saga orquestrada do pedido, como função pura: (estado, resposta) produz (novo estado, comandos).
/// Reserva o estoque, cobra o pagamento e, se a cobrança for recusada, compensa liberando o estoque.
/// Resposta fora de ordem ou repetida não muda nada, o que torna a saga tolerante a reentrega.
/// </summary>
public static class PedidoSaga
{
    public static Passo Iniciar(Guid pedidoId, long totalCentavos, IReadOnlyList<ItemPedido> itens) =>
        new(new EstadoSaga(pedidoId, StatusPedido.AguardandoEstoque, totalCentavos),
            [new ReservarEstoque(pedidoId, itens)],
            true);

    public static Passo Reagir(EstadoSaga estado, IMensagem resposta)
    {
        if (resposta.PedidoId != estado.PedidoId)
        {
            throw new ArgumentException("A resposta é de outro pedido.", nameof(resposta));
        }

        return (estado.Status, resposta) switch
        {
            (StatusPedido.AguardandoEstoque, EstoqueReservado) =>
                Ir(estado with { Status = StatusPedido.AguardandoPagamento },
                    new CobrarPagamento(estado.PedidoId, estado.TotalCentavos)),

            (StatusPedido.AguardandoEstoque, EstoqueIndisponivel r) =>
                Ir(estado with { Status = StatusPedido.Cancelado, Motivo = r.Motivo }),

            (StatusPedido.AguardandoPagamento, PagamentoAprovado) =>
                Ir(estado with { Status = StatusPedido.Confirmado }),

            (StatusPedido.AguardandoPagamento, PagamentoRecusado r) =>
                Ir(estado with { Status = StatusPedido.Compensando, Motivo = r.Motivo },
                    new LiberarEstoque(estado.PedidoId)),

            (StatusPedido.Compensando, EstoqueLiberado) =>
                Ir(estado with { Status = StatusPedido.Cancelado }),

            _ => Passo.SemMudanca(estado),
        };
    }

    private static Passo Ir(EstadoSaga novo, params IMensagem[] comandos) => new(novo, comandos, true);
}
