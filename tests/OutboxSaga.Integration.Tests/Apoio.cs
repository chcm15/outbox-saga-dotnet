using Npgsql;
using OutboxSaga.Infrastructure;

namespace OutboxSaga.Integration.Tests;

internal static class Apoio
{
    /// <summary>SKU único por teste: os testes dividem o banco e não podem disputar o mesmo saldo.</summary>
    public static async Task<string> NovoSkuAsync(NpgsqlDataSource banco, int disponivel)
    {
        var sku = "SKU-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        await Esquema.SemearEstoqueAsync(banco, new Dictionary<string, int> { [sku] = disponivel });
        return sku;
    }

    public static async Task<T> EscalarAsync<T>(NpgsqlDataSource banco, string sql, params object[] parametros)
    {
        await using var cmd = banco.CreateCommand(sql);
        foreach (var p in parametros)
        {
            cmd.Parameters.AddWithValue(p);
        }

        return (T)(await cmd.ExecuteScalarAsync())!;
    }

    public static Task<int> SaldoAsync(NpgsqlDataSource banco, string sku) =>
        EscalarAsync<int>(banco, "select disponivel from estoque where sku = $1", sku);

    /// <summary>Espera o pedido chegar a um estado final. Falha com o último estado visto se demorar demais.</summary>
    public static async Task<PedidoView> AguardarFimAsync(Pedidos pedidos, Guid id, TimeSpan? limite = null)
    {
        var prazo = DateTime.UtcNow + (limite ?? TimeSpan.FromSeconds(30));
        PedidoView? atual = null;
        while (DateTime.UtcNow < prazo)
        {
            atual = await pedidos.ObterAsync(id);
            if (atual is { Status: "Confirmado" or "Cancelado" })
            {
                return atual;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException($"Pedido {id} não terminou. Último estado: {atual?.Status ?? "inexistente"}.");
    }
}
