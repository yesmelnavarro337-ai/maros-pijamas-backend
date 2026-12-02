namespace Maros.Application.DTOs.Products;

public record StylePriceInputDto(
    Guid StyleId,
    decimal? Price
);
