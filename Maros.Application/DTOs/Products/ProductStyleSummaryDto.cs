namespace Maros.Application.DTOs.Products;

public record ProductStyleSummaryDto(
    Guid StyleId,
    string Name,
    decimal? Price = null,
    decimal? PriceHombre = null,
    decimal? PriceMujer = null
);
