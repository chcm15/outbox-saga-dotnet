namespace OutboxSaga.Core;

/// <summary>Gateway de pagamento simulado: recusa acima do limite, o que permite exercitar a compensação.</summary>
public static class RegraDePagamento
{
    public const long LimiteCentavos = 500_000;

    public static bool Aprova(long totalCentavos) => totalCentavos <= LimiteCentavos;
}
