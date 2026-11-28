using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Maros.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RemoveOrphanProductStyles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Limpiar estilos asignados masivamente que no corresponden a variantes reales del producto.
            // Aplica principalmente a Short - Tiras (Mujer), Short - Camiseta (Infantil) y Pantalón - Camiseta (Infantil)
            // que fueron inyectados indiscriminadamente a todos los productos activos sin selección en el admin.
            migrationBuilder.Sql("""
                DELETE FROM "ProductStyles" ps
                WHERE ps."StyleId" IN (
                    '11111111-1111-1111-1111-111111111110',
                    '11111111-1111-1111-1111-111111111204',
                    '11111111-1111-1111-1111-111111111205'
                )
                AND NOT EXISTS (
                    SELECT 1 FROM "ProductVariants" pv
                    INNER JOIN "Styles" s ON s."Id" = ps."StyleId"
                    WHERE pv."ProductId" = ps."ProductId"
                      AND lower(btrim(pv."StyleName")) = lower(btrim(s."Name"))
                );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // No-op: no se restauran asignaciones artificiales
        }
    }
}
