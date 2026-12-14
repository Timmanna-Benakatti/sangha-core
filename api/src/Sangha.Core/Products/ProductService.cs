using System.Text.Json;
using Dapper;
using Npgsql;
using Sangha.Core.Common;

namespace Sangha.Core.Products;

public sealed record ProductDto(string Code, string Kind, string NameEn, string NameKn, JsonElement Rules, decimal? Rate);

public static class ProductService
{
    private sealed record Row(string Code, string Kind, string NameEn, string NameKn, string Rules, decimal? Rate);

    /// <summary>Active products with their rules and today's rate, for forms that need limits and fees.</summary>
    public static async Task<IReadOnlyList<ProductDto>> ActiveAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("account.view");
        var rows = await conn.QueryAsync<Row>(
            """
            SELECT p.code AS "Code", p.kind AS "Kind", p.name_en AS "NameEn", p.name_kn AS "NameKn", p.rules::text AS "Rules",
                   (SELECT r.rate FROM product_rate r WHERE r.product_id = p.id AND r.effective_from <= current_date
                     ORDER BY r.effective_from DESC LIMIT 1) AS "Rate"
              FROM product p WHERE p.is_active ORDER BY p.id
            """);
        return rows.Select(r => new ProductDto(r.Code, r.Kind, r.NameEn, r.NameKn, JsonDocument.Parse(r.Rules).RootElement.Clone(), r.Rate)).ToList();
    }
}
