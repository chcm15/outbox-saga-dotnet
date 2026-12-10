namespace OutboxSaga.Core;

/// <summary>Filas do sistema e a regra que diz para onde vai cada mensagem.</summary>
public static class Filas
{
    public const string Estoque = "estoque.comandos";
    public const string Pagamento = "pagamento.comandos";
    public const string Saga = "saga.respostas";

    public static IReadOnlyList<string> Todas { get; } = [Estoque, Pagamento, Saga];

    public static string Destino(IMensagem mensagem) => mensagem switch
    {
        ReservarEstoque or LiberarEstoque => Estoque,
        CobrarPagamento => Pagamento,
        EstoqueReservado or EstoqueIndisponivel or EstoqueLiberado or PagamentoAprovado or PagamentoRecusado => Saga,
        _ => throw new ArgumentOutOfRangeException(nameof(mensagem), mensagem.GetType().Name, "Mensagem sem destino conhecido."),
    };
}
