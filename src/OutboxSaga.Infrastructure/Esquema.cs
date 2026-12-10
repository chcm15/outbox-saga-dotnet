using Npgsql;

namespace OutboxSaga.Infrastructure;

public static class Esquema
{
    public static async Task CriarAsync(NpgsqlDataSource banco, CancellationToken ct = default)
    {
        await using var stream = typeof(Esquema).Assembly.GetManifestResourceStream("OutboxSaga.Infrastructure.Schema.sql")
            ?? throw new InvalidOperationException("Schema.sql não encontrado nos recursos.");
        using var leitor = new StreamReader(stream);
        var sql = await leitor.ReadToEndAsync(ct);

        await using var cmd = banco.CreateCommand(sql);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Estoque inicial fictício para rodar localmente.</summary>
    public static async Task SemearEstoqueAsync(NpgsqlDataSource banco, IReadOnlyDictionary<string, int> estoque, CancellationToken ct = default)
    {
        foreach (var (sku, quantidade) in estoque)
        {
            await using var cmd = banco.CreateCommand(
                "insert into estoque (sku, disponivel) values ($1, $2) on conflict (sku) do nothing");
            cmd.Parameters.AddWithValue(sku);
            cmd.Parameters.AddWithValue(quantidade);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }
}
