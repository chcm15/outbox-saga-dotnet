using System.Collections.Frozen;
using System.Text.Json;

namespace OutboxSaga.Core;

/// <summary>
/// Converte mensagens em (tipo, JSON) e de volta. O tipo é o nome curto do record, gravado na outbox
/// e enviado no cabeçalho "type" da mensagem AMQP.
/// </summary>
public static class CatalogoDeMensagens
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly FrozenDictionary<string, Type> Tipos = new[]
    {
        typeof(ReservarEstoque), typeof(LiberarEstoque), typeof(CobrarPagamento),
        typeof(EstoqueReservado), typeof(EstoqueIndisponivel), typeof(EstoqueLiberado),
        typeof(PagamentoAprovado), typeof(PagamentoRecusado),
    }.ToFrozenDictionary(t => t.Name, StringComparer.Ordinal);

    public static (string Tipo, string Conteudo) Serializar(IMensagem mensagem)
    {
        var tipo = mensagem.GetType();
        if (!Tipos.ContainsKey(tipo.Name))
        {
            throw new ArgumentException($"Tipo de mensagem não registrado: {tipo.Name}.", nameof(mensagem));
        }

        return (tipo.Name, JsonSerializer.Serialize(mensagem, tipo, Json));
    }

    public static IMensagem Desserializar(string tipo, string conteudo)
    {
        if (!Tipos.TryGetValue(tipo, out var clr))
        {
            throw new FormatException($"Tipo de mensagem desconhecido: '{tipo}'.");
        }

        return (IMensagem?)JsonSerializer.Deserialize(conteudo, clr, Json)
            ?? throw new FormatException($"Conteúdo vazio para a mensagem '{tipo}'.");
    }
}
