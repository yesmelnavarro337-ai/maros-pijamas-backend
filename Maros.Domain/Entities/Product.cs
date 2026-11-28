using Maros.Domain.Common;
using Maros.Domain.Enums;

namespace Maros.Domain.Entities;

public class Product : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal BasePrice { get; set; }
    public ProductStatus Status { get; set; } = ProductStatus.Borrador;
    public bool FeaturedHome { get; set; }
    public int? FeaturedHomeOrder { get; set; }
    public bool IsFeaturedCatalog { get; set; }
    public int? CatalogOrder { get; set; }
    public bool AllowCustomization { get; set; } = true;
    public Guid? CustomizationModelId { get; set; }
    public CustomizationOption? CustomizationModel { get; set; }
    public string DeliveryTime { get; set; } = string.Empty;
    public bool IsDeleted { get; set; }

    // SEO
    public string SeoTitle { get; set; } = string.Empty;
    public string SeoDescription { get; set; } = string.Empty;
    public string SeoSlug { get; set; } = string.Empty;
    public string? SeoSocialImageUrl { get; set; }
    public string? SeoAltText { get; set; }

public ICollection<ProductImage> Images { get; set; } = new List<ProductImage>();
    public ICollection<ProductVariant> Variants { get; set; } = new List<ProductVariant>();
    public ICollection<ProductCategory> ProductCategories { get; set; } = new List<ProductCategory>();
    public ICollection<ProductCollection> ProductCollections { get; set; } = new List<ProductCollection>();
    public ICollection<ProductStyle> ProductStyles { get; set; } = new List<ProductStyle>();
}
