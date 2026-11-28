using Maros.Domain.Entities;
using Maros.Domain.Enums;
using Maros.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace Maros.Infrastructure.Persistence;

public static class ProductStylesSeed
{
    public static readonly (Guid Id, string Name, string Slug, StyleLine Line, int DisplayOrder) ShortTirasMujer = (
        Guid.Parse("11111111-1111-1111-1111-111111111110"),
        "Short - Tiras (Mujer)",
        "short-tiras-mujer",
        StyleLine.Adulto,
        10
    );

    public static readonly (Guid Id, string Name, string Slug, StyleLine Line, int DisplayOrder) ShortCamisetaInfantil = (
        Guid.Parse("11111111-1111-1111-1111-111111111204"),
        "Short - Camiseta (Infantil)",
        "short-camiseta-infantil",
        StyleLine.Infantil,
        11
    );

    public static readonly (Guid Id, string Name, string Slug, StyleLine Line, int DisplayOrder) PantalonCamisetaInfantil = (
        Guid.Parse("11111111-1111-1111-1111-111111111205"),
        "Pantalón - Camiseta (Infantil)",
        "pantalon-camiseta-infantil",
        StyleLine.Infantil,
        12
    );

    /// <summary>
    /// Garantiza que los estilos del catálogo canónico existan en la base de datos (Styles).
    /// NO asigna estilos masivamente a los productos, respetando estrictamente
    /// las asociaciones asignadas explícitamente desde el panel de administración.
    /// </summary>
    public static async Task SeedNewStylesAsync(MarosDbContext db)
    {
        var definitions = new[] { ShortTirasMujer, ShortCamisetaInfantil, PantalonCamisetaInfantil };

        var existingCount = await db.Styles.CountAsync(s => s.Id == ShortTirasMujer.Id || s.Id == ShortCamisetaInfantil.Id || s.Id == PantalonCamisetaInfantil.Id);
        if (existingCount == 3) return;

        foreach (var def in definitions)
        {
            var existing = await db.Styles.FirstOrDefaultAsync(s => s.Id == def.Id || s.Slug == def.Slug || s.Name == def.Name);
            if (existing == null)
            {
                existing = new Style
                {
                    Id = def.Id,
                    Name = def.Name,
                    Slug = def.Slug,
                    Line = def.Line,
                    DisplayOrder = def.DisplayOrder,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };
                db.Styles.Add(existing);
            }
        }

        await db.SaveChangesAsync();
    }
}

