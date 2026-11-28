using Maros.Domain.Entities;
using System.Linq.Expressions;

namespace Maros.Domain.Interfaces;

public interface IProductRepository
{
    IQueryable<Product> QueryAll();
    Task<Product?> GetByIdAsync(Guid id);
    Task<Product?> GetBySlugAsync(string slug);
    Task<List<Product>> GetPublicAsync(Guid? categoryId, Guid? collectionId, string? search, List<string>? categorySlugs = null, List<string>? sizes = null, List<string>? colors = null);
    Task<List<Product>> GetFeaturedHomeAsync();
    Task<List<Product>> GetFeaturedHomeEntitiesAsync(bool asNoTracking = false);
    Task<List<Product>> GetFeaturedCatalogAsync(bool asNoTracking = false);
    Task<List<Product>> GetByIdsAsync(IEnumerable<Guid> ids, bool asNoTracking = false);
    Task<List<Product>> GetCustomizableAsync(int pageNumber, int pageSize);
    Task<int> CountCustomizableAsync();
    Task<bool> SlugExistsAsync(string slug, Guid? excludeId = null);
    Task<bool> SkuExistsAsync(string sku, Guid? excludeProductId = null);
    Task AddAsync(Product product);
    void Remove(Product product);
    void RemoveVariantsRange(IEnumerable<ProductVariant> variants);
    void RemoveImagesRange(IEnumerable<ProductImage> images);
    void RemoveProductCategoriesRange(IEnumerable<ProductCategory> productCategories);
    void RemoveProductCollectionsRange(IEnumerable<ProductCollection> productCollections);
    void AddVariant(ProductVariant variant);
    void AddVariantsRange(IEnumerable<ProductVariant> variants);
    Task<HashSet<string>> GetExistingSkusAsync(IEnumerable<string> skus, Guid? excludeProductId = null);
    Task<HashSet<string>> GetSkusStartingWithAsync(string prefix, Guid? excludeProductId = null);
    void AddImage(ProductImage image);
    Task SaveChangesAsync();
}
