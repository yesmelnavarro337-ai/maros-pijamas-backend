using Maros.Application.Common;
using Maros.Application.DTOs.Categories;
using Maros.Application.DTOs.Products;
using Maros.Application.Interfaces;
using Maros.Domain.Entities;
using Maros.Domain.Enums;
using Maros.Domain.Interfaces;

namespace Maros.Application.Services;

public class ProductService : IProductService
{
    private readonly IProductRepository _productRepository;
    private readonly ICategoryRepository _categoryRepository;
    private readonly ISeasonRepository _seasonRepository;
    private readonly IStyleRepository _styleRepository;
    private readonly IPaginationService _paginationService;
    private readonly ICacheService? _cacheService;

    public ProductService(
        IProductRepository productRepository,
        ICategoryRepository categoryRepository,
        ISeasonRepository seasonRepository,
        IStyleRepository styleRepository,
        IPaginationService paginationService,
        ICacheService? cacheService = null)
    {
        _productRepository = productRepository;
        _categoryRepository = categoryRepository;
        _seasonRepository = seasonRepository;
        _styleRepository = styleRepository;
        _paginationService = paginationService;
        _cacheService = cacheService;
    }

    private void InvalidateProductCache()
    {
        _cacheService?.RemoveByPrefix("public:products");
        _cacheService?.RemoveByPrefix("public:product:");
        _cacheService?.Remove("public:featured-catalog");
        _cacheService?.Remove("public:home");
    }

    public async Task<PagedResult<ProductResponseDto>> GetAllAsync(ProductQueryParams query)
    {
        var products = _productRepository.QueryAll().Where(p => !p.IsDeleted);

        if (query.CategoryId.HasValue)
            products = products.Where(p => p.ProductCategories.Any(pc => pc.CategoryId == query.CategoryId.Value));

        if (!string.IsNullOrWhiteSpace(query.Status) &&
            !query.Status.Equals("all", StringComparison.OrdinalIgnoreCase) &&
            !query.Status.Equals("todos", StringComparison.OrdinalIgnoreCase))
        {
            var st = query.Status.ToLowerInvariant();
            if (st is "active" or "activo")
            {
                products = products.Where(p => p.Status == ProductStatus.Activo);
            }
            else if (st is "lowstock" or "stockbajo")
            {
                products = products.Where(p => p.Status == ProductStatus.Activo && p.Variants.Sum(v => v.Stock) > 0 && p.Variants.Sum(v => v.Stock) <= 3);
            }
            else if (st is "outofstock" or "sinstock")
            {
                products = products.Where(p => p.Status == ProductStatus.Activo && p.Variants.Sum(v => v.Stock) == 0);
            }
            else if (Enum.TryParse<ProductStatus>(query.Status, ignoreCase: true, out var enumStatus))
            {
                products = products.Where(p => p.Status == enumStatus);
            }
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            products = products.Where(p => p.Name.Contains(search) || p.Slug.Contains(search) || p.Variants.Any(v => v.Sku.Contains(search)));
        }

        if (query.SeasonId.HasValue)
        {
            var season = await _seasonRepository.GetByIdAsync(query.SeasonId.Value);
            if (season != null)
            {
                products = products.Where(p => p.ProductCollections.Any(pc => pc.CollectionId == season.CollectionId));
            }
        }

        products = ApplySorting(products, query.SortBy, query.SortDescending);

        var seasons = await _seasonRepository.GetAllAsync();

        var paged = await _paginationService.PaginateAsync(products, query.PageNumber, query.PageSize);
        var dtos = paged.Items.Select(p => ToDto(p, seasons)).ToList();

        return new PagedResult<ProductResponseDto>(dtos, paged.PageNumber, paged.PageSize, paged.TotalCount);
    }

    public async Task<ProductMetricsDto> GetMetricsAsync()
    {
        var allProducts = _productRepository.QueryAll().Where(p => !p.IsDeleted).ToList();
        var activeProducts = allProducts.Where(p => p.Status == ProductStatus.Activo).ToList();

        var now = DateTime.UtcNow;
        var periodStart = now.AddDays(-30);
        var prevPeriodStart = now.AddDays(-60);

        var currentActiveCount = activeProducts.Count(p => p.CreatedAt >= periodStart);
        var prevActiveCount = activeProducts.Count(p => p.CreatedAt >= prevPeriodStart && p.CreatedAt < periodStart);

        double variationPct = prevActiveCount == 0
            ? (currentActiveCount > 0 ? 100.0 : 0.0)
            : Math.Round(((double)(currentActiveCount - prevActiveCount) / prevActiveCount) * 100.0, 1);

        var lowStockCount = activeProducts.Count(p =>
        {
            var stock = p.Variants.Sum(v => v.Stock);
            return stock > 0 && stock <= 3;
        });

        var outOfStockCount = activeProducts.Count(p => p.Variants.Sum(v => v.Stock) == 0);

        return new ProductMetricsDto(
            ActiveProductsCount: activeProducts.Count,
            ActiveProductsVariationPercentage: variationPct,
            LowStockCount: lowStockCount,
            OutOfStockCount: outOfStockCount
        );
    }

    public async Task<ProductResponseDto> GetByIdAsync(Guid id)
    {
        var product = await _productRepository.GetByIdAsync(id)
            ?? throw new AppException("Producto no encontrado.", 404);

        var seasons = await _seasonRepository.GetAllAsync();
        return ToDto(product, seasons);
    }

    public async Task<ProductResponseDto> CreateAsync(ProductCreateDto request)
    {
        var primaryCategoryName = await ValidateCategoriesAsync(request.CategoryIds);
        ValidateStatus(request.Status, out var status);
        await ProcessAndValidateVariantSkusAsync(request.Variants, excludeProductId: null, primaryCategoryName, request.Name);

        var slug = SlugGenerator.Generate(request.Name);
        if (await _productRepository.SlugExistsAsync(slug))
            throw new AppException("Ya existe un producto con un nombre equivalente.", 409);

        var product = new Product
        {
            Name = request.Name,
            Slug = slug,
            Description = request.Description,
            BasePrice = request.BasePrice,
            Status = status,
            FeaturedHome = request.FeaturedHome,
            AllowCustomization = request.AllowCustomization,
            CustomizationModelId = request.CustomizationModelId,
            DeliveryTime = request.DeliveryTime,
            SeoTitle = request.SeoTitle,
            SeoDescription = request.SeoDescription,
            SeoSlug = slug,
            SeoSocialImageUrl = request.SeoSocialImageUrl,
            SeoAltText = request.SeoAltText,
        };

        ApplyImages(product, request.ImageUrls, request.Images);
        ApplyVariants(product, request.Variants);
        ApplyProductCategories(product, request.CategoryIds, request.CategoryPrices);
        ApplyCollections(product, request.CollectionIds);
        await ApplyStylesAsync(product, request.StyleIds, request.StylePrices);

        await _productRepository.AddAsync(product);
        await _productRepository.SaveChangesAsync();
        InvalidateProductCache();

        var created = await _productRepository.GetByIdAsync(product.Id);
        var seasons = await _seasonRepository.GetAllAsync();
        return ToDto(created!, seasons);
    }

    public async Task<ProductResponseDto> UpdateAsync(Guid id, ProductUpdateDto request)
    {
        var product = await _productRepository.GetByIdAsync(id)
            ?? throw new AppException("Producto no encontrado.", 404);

        var primaryCategoryName = await ValidateCategoriesAsync(request.CategoryIds);
        ValidateStatus(request.Status, out var status);
        await ProcessAndValidateVariantSkusAsync(request.Variants, excludeProductId: id, primaryCategoryName, request.Name);

        var slug = SlugGenerator.Generate(request.Name);
        if (await _productRepository.SlugExistsAsync(slug, excludeId: id))
            throw new AppException("Ya existe otro producto con un nombre equivalente.", 409);

        var now = DateTime.UtcNow;

        product.Name = request.Name;
        product.Slug = slug;
        product.Description = request.Description;
        product.BasePrice = request.BasePrice;
        product.Status = status;
        product.FeaturedHome = request.FeaturedHome;
        product.AllowCustomization = request.AllowCustomization;
        product.CustomizationModelId = request.CustomizationModelId;
        product.DeliveryTime = request.DeliveryTime;
        product.SeoTitle = request.SeoTitle;
        product.SeoDescription = request.SeoDescription;
        product.SeoSlug = slug;
        product.SeoSocialImageUrl = request.SeoSocialImageUrl;
        product.SeoAltText = request.SeoAltText;
        product.UpdatedAt = now;

        SyncImages(product, request.ImageUrls, request.Images, _productRepository, now);
        SyncVariants(product, request.Variants, _productRepository, now);

        // Sync Styles from DTO to product styles collection
        await SyncStylesAsync(product, request.StyleIds, request.StylePrices);

        SyncProductCategories(product, request.CategoryIds, request.CategoryPrices, _productRepository);
        SyncProductCollections(product, request.CollectionIds, _productRepository);

        try
        {
            await _productRepository.SaveChangesAsync();
            InvalidateProductCache();
        }
        catch (Exception ex) when (ex.GetType().Name.Contains("Concurrency"))
        {
            throw new AppException("No se pudo actualizar el producto debido a un conflicto de concurrencia con los registros de la base de datos.", 409, ex);
        }

        var updated = await _productRepository.GetByIdAsync(id);
        var seasons = await _seasonRepository.GetAllAsync();
        return ToDto(updated!, seasons);
    }

    public async Task RemoveAsync(Guid id)
    {
        var product = await _productRepository.GetByIdAsync(id)
            ?? throw new AppException("Producto no encontrado.", 404);

        product.IsDeleted = true;
        product.UpdatedAt = DateTime.UtcNow;
        await _productRepository.SaveChangesAsync();
        InvalidateProductCache();
    }

    public async Task<List<ProductPublicListDto>> GetPublicListAsync(
        Guid? categoryId,
        Guid? collectionId,
        string? search,
        string? categories = null,
        string? sizes = null,
        string? colors = null)
    {
        var categorySlugs = ParseCsvList(categories);
        var sizeList = ParseCsvList(sizes);
        var colorList = ParseCsvList(colors);

        var products = await _productRepository.GetPublicAsync(
            categoryId, collectionId, search, categorySlugs, sizeList, colorList);
        return products.Select(ToPublicListDto).ToList();
    }

    private static List<string> ParseCsvList(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? new List<string>()
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    public async Task<ProductPublicDetailDto> GetPublicDetailBySlugAsync(string slug)
    {
        var product = await _productRepository.GetBySlugAsync(slug)
            ?? throw new AppException("Producto no encontrado.", 404);
        return ToPublicDetailDto(product);
    }

    public async Task<List<DTOs.Common.ProductSummaryDto>> GetFeaturedHomeAsync()
    {
        var products = await _productRepository.GetFeaturedHomeAsync();
        return products.Select(p =>
        {
            var categories = GetCategorySummaries(p);
            var primaryStyle = GetPrimaryStyleName(p);
            return new DTOs.Common.ProductSummaryDto(
                p.Id, p.Name, p.Slug, p.BasePrice,
                p.Images.OrderBy(i => i.Order).Select(i => i.Url).FirstOrDefault(),
                p.Images.OrderBy(i => i.Order).Select(i => i.Url).ToList(),
                GetCategoryName(categories),
                primaryStyle,
                p.Variants.Select(v => v.Size).Distinct().ToList(),
                GetPrimaryStylePrice(p, primaryStyle)
            );
        }).ToList();
    }

    public async Task<List<ProductPublicListDto>> GetFeaturedCatalogAsync()
    {
        var products = await _productRepository.GetFeaturedCatalogAsync();
        return products
            .Where(p => !p.IsDeleted && p.Status == ProductStatus.Activo)
            .Select(ToPublicListDto)
            .ToList();
    }

    public async Task<List<ProductFeaturedSelectionDto>> GetFeaturedCatalogSelectionAsync()
    {
        var products = await _productRepository.GetFeaturedCatalogAsync();
        return products
            .Where(p => !p.IsDeleted && p.Status == ProductStatus.Activo)
            .OrderBy(p => p.CatalogOrder)
            .Select(p => new ProductFeaturedSelectionDto(
                p.Id,
                p.Name,
                p.Slug,
                p.BasePrice,
                p.Images.OrderBy(i => i.Order).Select(i => i.Url).FirstOrDefault(),
                p.CatalogOrder))
            .ToList();
    }

    public async Task<List<ProductFeaturedSelectionDto>> SetFeaturedCatalogAsync(List<Guid> productIds)
    {
        if (productIds == null)
            throw new AppException("Debes enviar la lista de productos destacados.", 400);

        var ids = productIds.Distinct().ToList();
        if (ids.Count > 12)
            throw new AppException("El catálogo destacado admite máximo 12 productos.", 400);
        if (ids.Count != productIds.Count)
            throw new AppException("Los productos del catálogo destacado no pueden repetirse.", 400);

        var current = await _productRepository.GetFeaturedCatalogAsync(asNoTracking: false);
        foreach (var product in current)
        {
            product.IsFeaturedCatalog = false;
            product.CatalogOrder = null;
        }

        if (ids.Count > 0)
        {
            var selected = await _productRepository.GetByIdsAsync(ids, asNoTracking: false);
            var found = selected.Select(s => s.Id).ToHashSet();
            var missing = ids.Where(id => !found.Contains(id)).ToList();
            if (missing.Count > 0)
                throw new AppException("Uno o más productos seleccionados no existen.", 400);

            var inactive = selected.Where(p => p.Status != ProductStatus.Activo).Select(p => p.Name).ToList();
            if (inactive.Count > 0)
                throw new AppException($"Los siguientes productos no están activos: {string.Join(", ", inactive)}.", 400);

            for (var i = 0; i < ids.Count; i++)
            {
                var product = selected.First(p => p.Id == ids[i]);
                product.IsFeaturedCatalog = true;
                product.CatalogOrder = i + 1;
            }
        }

        await _productRepository.SaveChangesAsync();
        InvalidateProductCache();

        return await GetFeaturedCatalogSelectionAsync();
    }

    public async Task<List<ProductFeaturedHomeSelectionDto>> GetFeaturedHomeSelectionAsync()
    {
        var products = await _productRepository.GetFeaturedHomeEntitiesAsync(asNoTracking: true);
        return products
            .Where(p => !p.IsDeleted && p.Status == ProductStatus.Activo)
            .OrderBy(p => p.FeaturedHomeOrder ?? int.MaxValue)
            .Select(p => new ProductFeaturedHomeSelectionDto(
                p.Id,
                p.Name,
                p.Slug,
                p.BasePrice,
                p.Images.OrderBy(i => i.Order).Select(i => i.Url).FirstOrDefault(),
                p.FeaturedHomeOrder))
            .ToList();
    }

    public async Task<List<ProductFeaturedHomeSelectionDto>> SetFeaturedHomeAsync(List<Guid> productIds)
    {
        if (productIds == null)
            throw new AppException("Debes enviar la lista de productos destacados del Home.", 400);

        var ids = productIds.Distinct().ToList();
        if (ids.Count > 8)
            throw new AppException("La vitrina del Home admite máximo 8 productos.", 400);
        if (ids.Count != productIds.Count)
            throw new AppException("Los productos destacados del Home no pueden repetirse.", 400);

        var current = await _productRepository.GetFeaturedHomeEntitiesAsync(asNoTracking: false);
        foreach (var product in current)
        {
            product.FeaturedHome = false;
            product.FeaturedHomeOrder = null;
        }

        if (ids.Count > 0)
        {
            var selected = await _productRepository.GetByIdsAsync(ids, asNoTracking: false);
            var found = selected.Select(s => s.Id).ToHashSet();
            var missing = ids.Where(id => !found.Contains(id)).ToList();
            if (missing.Count > 0)
                throw new AppException("Uno o más productos seleccionados no existen.", 400);

            var inactive = selected.Where(p => p.Status != ProductStatus.Activo).Select(p => p.Name).ToList();
            if (inactive.Count > 0)
                throw new AppException($"Los siguientes productos no están activos: {string.Join(", ", inactive)}.", 400);

            for (var i = 0; i < ids.Count; i++)
            {
                var product = selected.First(p => p.Id == ids[i]);
                product.FeaturedHome = true;
                product.FeaturedHomeOrder = i + 1;
            }
        }

        await _productRepository.SaveChangesAsync();
        InvalidateProductCache();

        return await GetFeaturedHomeSelectionAsync();
    }

    public async Task<ProductResponseDto> ToggleFeaturedHomeAsync(Guid id, bool featuredHome, int? order = null)
    {
        var product = await _productRepository.GetByIdAsync(id)
            ?? throw new AppException("Producto no encontrado.", 404);

        if (featuredHome)
        {
            if (product.Status != ProductStatus.Activo)
                throw new AppException("Solo los productos activos pueden destacarse en el Home.", 400);

            var current = await _productRepository.GetFeaturedHomeEntitiesAsync(asNoTracking: false);
            var others = current.Where(p => p.Id != id).ToList();
            if (others.Count >= 8)
                throw new AppException("La vitrina del Home admite máximo 8 productos.", 400);

            product.FeaturedHome = true;
            product.FeaturedHomeOrder = order ?? (others.Count + 1);
        }
        else
        {
            product.FeaturedHome = false;
            product.FeaturedHomeOrder = null;

            var remaining = await _productRepository.GetFeaturedHomeEntitiesAsync(asNoTracking: false);
            var activeRemaining = remaining
                .Where(p => p.Id != id)
                .OrderBy(p => p.FeaturedHomeOrder ?? int.MaxValue)
                .ToList();

            for (var i = 0; i < activeRemaining.Count; i++)
            {
                activeRemaining[i].FeaturedHomeOrder = i + 1;
            }
        }

        await _productRepository.SaveChangesAsync();
        InvalidateProductCache();

        var seasons = await _seasonRepository.GetAllAsync();
        return ToDto(product, seasons);
    }

    public async Task<CustomizableProductsPageDto> GetCustomizableAsync(int page, int pageSize)
    {
        var safePage = Math.Max(1, page);
        var safePageSize = Math.Clamp(pageSize, 1, 100);

        var totalCount = await _productRepository.CountCustomizableAsync();
        var products = await _productRepository.GetCustomizableAsync(safePage, safePageSize);

        return new CustomizableProductsPageDto(
            products.Select(ToPublicListDto).ToList(),
            safePage,
            safePageSize,
            totalCount,
            safePage * safePageSize < totalCount);
    }

    // ─── Helpers privados ──────────────────────────────────────────

    private static IQueryable<Product> ApplySorting(IQueryable<Product> query, string? sortBy, bool descending)
    {
        Func<IQueryable<Product>, IOrderedQueryable<Product>> order = sortBy?.ToLowerInvariant() switch
        {
            "name" => descending ? q => q.OrderByDescending(p => p.Name) : q => q.OrderBy(p => p.Name),
            "price" => descending ? q => q.OrderByDescending(p => p.BasePrice) : q => q.OrderBy(p => p.BasePrice),
            _ => descending ? q => q.OrderByDescending(p => p.CreatedAt) : q => q.OrderBy(p => p.CreatedAt),
        };
        return order(query);
    }

    /// <summary>
    /// Valida que las categorías existan. Devuelve el nombre de la primera,
    /// usada como componente CAT del motor de SKUs.
    /// </summary>
    private async Task<string?> ValidateCategoriesAsync(List<Guid> categoryIds)
    {
        string? firstCategoryName = null;
        foreach (var categoryId in categoryIds.Where(id => id != Guid.Empty).Distinct())
        {
            var category = await _categoryRepository.GetByIdAsync(categoryId);
            if (category is null)
                throw new AppException("La categoría seleccionada no existe.", 400);
            firstCategoryName ??= category.Name;
        }
        return firstCategoryName;
    }

    private static void ValidateStatus(string statusInput, out ProductStatus status)
    {
        if (!Enum.TryParse(statusInput, ignoreCase: true, out status))
            throw new AppException("Estado de producto inválido.", 400);
    }

    /// <summary>
    /// Validación masiva de SKUs en memoria O(N) con solo 2 consultas SQL:
    /// una IN para los SKUs manuales y una LIKE por el prefijo del producto
    /// para las reservas del asignador anticolisión. Reemplaza al patrón
    /// anterior de una consulta ExistsAsync por variante (600+ round-trips).
    /// </summary>
    private async Task ProcessAndValidateVariantSkusAsync(
        List<ProductVariantInputDto> variants,
        Guid? excludeProductId,
        string? categoryName,
        string? productName)
    {
        if (variants.Count == 0) return;

        // 1) Normaliza los SKUs manuales y detecta duplicados dentro del payload (case-insensitive).
        var manualSkus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < variants.Count; i++)
        {
            var sku = variants[i].Sku?.Trim();
            if (string.IsNullOrEmpty(sku)) continue;

            if (sku.Length > SkuGenerator.MaxSkuLength)
                throw new AppException($"El SKU '{sku}' supera el máximo de {SkuGenerator.MaxSkuLength} caracteres.", 400);

            if (sku != variants[i].Sku)
                variants[i] = variants[i] with { Sku = sku };

            if (!manualSkus.Add(sku))
                throw new AppException($"El SKU '{sku}' está repetido dentro del mismo producto. Por favor ingresa o genera uno distinto.", 400);
        }

        // 2) SKUs manuales ya usados por OTROS productos (una sola consulta IN).
        if (manualSkus.Count > 0)
        {
            var takenRaw = await _productRepository.GetExistingSkusAsync(manualSkus, excludeProductId);
            var taken = new HashSet<string>(takenRaw, StringComparer.OrdinalIgnoreCase);
            var conflict = variants.FirstOrDefault(v =>
                !string.IsNullOrWhiteSpace(v.Sku) && taken.Contains(v.Sku.Trim()));
            if (conflict is not null)
                throw new AppException($"El SKU '{conflict.Sku!.Trim()}' ya está en uso por otro producto. Por favor ingresa o genera uno distinto.", 409);
        }

        // 3) Generación en memoria para los que vienen vacíos: el asignador
        //    reserva manuales y todo el espacio de claves del prefijo del
        //    producto (base + sufijos ya existentes) con una consulta LIKE.
        var needsGeneration = variants.Any(v => string.IsNullOrWhiteSpace(v.Sku));
        if (!needsGeneration) return;

        var skuPrefix = $"{SkuGenerator.CategoryCode(categoryName)}-{SkuGenerator.ProductCode(productName)}-";
        var reserved = await _productRepository.GetSkusStartingWithAsync(skuPrefix, excludeProductId);
        reserved.UnionWith(manualSkus);

        var allocator = new SkuGenerator.BatchAllocator(reserved);
        for (var i = 0; i < variants.Count; i++)
        {
            var variant = variants[i];
            if (!string.IsNullOrWhiteSpace(variant.Sku)) continue;

            variants[i] = variant with
            {
                Sku = allocator.Allocate(new SkuGenerator.SkuInput(
                    categoryName,
                    productName,
                    variant.Size,
                    variant.ColorName,
                    variant.StyleName,
                    variant.MaterialName))
            };
        }
    }

    private static void ApplyImages(Product product, List<string> urls, List<ProductImageCreateDto>? images = null)
    {
        if (images != null && images.Count > 0)
        {
            for (int i = 0; i < images.Count; i++)
            {
                var img = images[i];
                product.Images.Add(new ProductImage
                {
                    Url = img.Url,
                    Order = img.Order > 0 ? img.Order : i,
                    ColorHex = string.IsNullOrWhiteSpace(img.ColorHex) ? null : img.ColorHex.Trim(),
                    ColorName = string.IsNullOrWhiteSpace(img.ColorName) ? null : img.ColorName.Trim(),
                });
            }
            return;
        }

        for (int i = 0; i < urls.Count; i++)
            product.Images.Add(new ProductImage { Url = urls[i], Order = i });
    }

    private static void ApplyVariants(Product product, List<ProductVariantInputDto> variants)
    {
        foreach (var v in variants)
        {
            product.Variants.Add(new ProductVariant
            {
                Size = v.Size,
                ColorName = v.ColorName,
                ColorHex = v.ColorHex,
                Sku = v.Sku,
                Stock = v.ResolveStock(),
                IsAvailable = v.ResolveIsAvailable(),
                Price = v.Price,
                ImageUrl = v.ImageUrl,
                StyleName = v.StyleName,
                MaterialName = v.MaterialName,
            });
        }
    }

    private static void ApplyProductCategories(Product product, List<Guid> categoryIds, List<CategoryPriceInputDto>? categoryPrices = null)
    {
        var priceMap = categoryPrices?.ToDictionary(cp => cp.CategoryId, cp => cp);
        foreach (var categoryId in categoryIds.Where(id => id != Guid.Empty).Distinct())
        {
            CategoryPriceInputDto? cp = null;
            priceMap?.TryGetValue(categoryId, out cp);
            product.ProductCategories.Add(new ProductCategory
            {
                ProductId = product.Id,
                CategoryId = categoryId,
                Price = cp?.Price,
                SurchargeReason = string.IsNullOrWhiteSpace(cp?.SurchargeReason) ? null : cp.SurchargeReason.Trim()
            });
        }
    }

    private static void SyncImages(Product product, List<string> requestImageUrls, List<ProductImageUpdateDto>? requestImages, IProductRepository repository, DateTime now)
    {
        var existingDbImageIds = product.Images.Select(img => img.Id).ToHashSet();

        if (requestImages != null && requestImages.Count > 0)
        {
            var validIncomingExistingImageIds = requestImages
                .Where(img => img.Id.HasValue && img.Id.Value != Guid.Empty && existingDbImageIds.Contains(img.Id.Value))
                .Select(img => img.Id!.Value)
                .ToHashSet();

            var imagesToRemove = product.Images
                .Where(img => !validIncomingExistingImageIds.Contains(img.Id))
                .ToList();

            if (imagesToRemove.Count > 0)
            {
                repository.RemoveImagesRange(imagesToRemove);
                foreach (var image in imagesToRemove)
                    product.Images.Remove(image);
            }

            for (int i = 0; i < requestImages.Count; i++)
            {
                var dtoImage = requestImages[i];
                int order = dtoImage.Order > 0 ? dtoImage.Order : i;
                string? colorHex = string.IsNullOrWhiteSpace(dtoImage.ColorHex) ? null : dtoImage.ColorHex.Trim();
                string? colorName = string.IsNullOrWhiteSpace(dtoImage.ColorName) ? null : dtoImage.ColorName.Trim();

                bool isExistingInDb = dtoImage.Id.HasValue && dtoImage.Id.Value != Guid.Empty && existingDbImageIds.Contains(dtoImage.Id.Value);

                if (isExistingInDb)
                {
                    var existing = product.Images.FirstOrDefault(img => img.Id == dtoImage.Id!.Value);
                    if (existing != null)
                    {
                        existing.Url = dtoImage.Url;
                        existing.Order = order;
                        existing.ColorHex = colorHex;
                        existing.ColorName = colorName;
                        existing.UpdatedAt = now;
                    }
                    else
                    {
                        // Fallback: ID was in DTO but entity not found in collection after removal — insert as new
                        repository.AddImage(new ProductImage
                        {
                            ProductId = product.Id,
                            Url = dtoImage.Url,
                            Order = order,
                            ColorHex = colorHex,
                            ColorName = colorName,
                            CreatedAt = now,
                            UpdatedAt = now,
                        });
                    }
                }
                else
                {
                    // New image: use repository.AddImage to force EntityState.Added (INSERT)
                    repository.AddImage(new ProductImage
                    {
                        ProductId = product.Id,
                        Url = dtoImage.Url,
                        Order = order,
                        ColorHex = colorHex,
                        ColorName = colorName,
                        CreatedAt = now,
                        UpdatedAt = now,
                    });
                }
            }
            return;
        }

        var fallbackIncoming = requestImageUrls
            .Select((url, index) => new { Url = url, Order = index })
            .ToList();
        var fallbackUrls = fallbackIncoming
            .Select(i => i.Url)
            .ToHashSet(StringComparer.Ordinal);

        var fallbackToRemove = product.Images
            .Where(img => !fallbackUrls.Contains(img.Url))
            .ToList();

        if (fallbackToRemove.Count > 0)
        {
            repository.RemoveImagesRange(fallbackToRemove);
            foreach (var image in fallbackToRemove)
                product.Images.Remove(image);
        }

        var usedFallbackImageIds = new HashSet<Guid>();

        foreach (var incoming in fallbackIncoming)
        {
            var existing = product.Images.FirstOrDefault(img =>
                img.Url.Equals(incoming.Url, StringComparison.Ordinal) && !usedFallbackImageIds.Contains(img.Id));

            if (existing is not null)
            {
                usedFallbackImageIds.Add(existing.Id);
                if (existing.Order != incoming.Order)
                {
                    existing.Order = incoming.Order;
                    existing.UpdatedAt = now;
                }
                continue;
            }

            // New image via fallback URL path: use repository.AddImage to force INSERT
            repository.AddImage(new ProductImage
            {
                ProductId = product.Id,
                Url = incoming.Url,
                Order = incoming.Order,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }
    }

    private static void SyncVariants(Product product, List<ProductVariantInputDto> requestVariants, IProductRepository repository, DateTime now)
    {
        var existingDbVariantIds = product.Variants.Select(v => v.Id).ToHashSet();

        var validIncomingExistingVariantIds = requestVariants
            .Where(v => v.Id.HasValue && v.Id.Value != Guid.Empty && existingDbVariantIds.Contains(v.Id.Value))
            .Select(v => v.Id!.Value)
            .ToHashSet();

        var variantsToRemove = product.Variants
            .Where(v => !validIncomingExistingVariantIds.Contains(v.Id))
            .ToList();

        if (variantsToRemove.Count > 0)
        {
            repository.RemoveVariantsRange(variantsToRemove);
            foreach (var variant in variantsToRemove)
                product.Variants.Remove(variant);
        }

        // Las nuevas variantes se acumulan y se insertan en un solo lote
        // (AddRange) para matrices de cientos de combinaciones.
        var newVariants = new List<ProductVariant>();

        foreach (var dtoVariant in requestVariants)
        {
            bool isExistingInDb = dtoVariant.Id.HasValue && dtoVariant.Id.Value != Guid.Empty && existingDbVariantIds.Contains(dtoVariant.Id.Value);

            if (isExistingInDb)
            {
                var existing = product.Variants.FirstOrDefault(v => v.Id == dtoVariant.Id!.Value);
                if (existing != null)
                {
                    existing.Size = dtoVariant.Size;
                    existing.ColorName = dtoVariant.ColorName;
                    existing.ColorHex = dtoVariant.ColorHex;
                    existing.Sku = dtoVariant.Sku;
                    existing.Stock = dtoVariant.ResolveStock();
                    existing.IsAvailable = dtoVariant.ResolveIsAvailable();
                    existing.Price = dtoVariant.Price;
                    existing.ImageUrl = dtoVariant.ImageUrl;
                    existing.StyleName = dtoVariant.StyleName;
                    existing.MaterialName = dtoVariant.MaterialName;
                    existing.UpdatedAt = now;
                    continue;
                }
            }

            // New variant (o fallback de ID no encontrado): insert como Added.
            newVariants.Add(new ProductVariant
            {
                ProductId = product.Id,
                Size = dtoVariant.Size,
                ColorName = dtoVariant.ColorName,
                ColorHex = dtoVariant.ColorHex,
                Sku = dtoVariant.Sku,
                Stock = dtoVariant.ResolveStock(),
                IsAvailable = dtoVariant.ResolveIsAvailable(),
                Price = dtoVariant.Price,
                ImageUrl = dtoVariant.ImageUrl,
                StyleName = dtoVariant.StyleName,
                MaterialName = dtoVariant.MaterialName,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        if (newVariants.Count > 0)
        {
            repository.AddVariantsRange(newVariants);
        }
    }

    private static void SyncProductCategories(Product product, List<Guid> requestCategoryIds, List<CategoryPriceInputDto>? categoryPrices, IProductRepository repository)
    {
        var incomingCategoryIds = requestCategoryIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToHashSet();

        var priceMap = categoryPrices?.ToDictionary(cp => cp.CategoryId, cp => cp);

        var productCategoriesToRemove = product.ProductCategories
            .Where(pc => !incomingCategoryIds.Contains(pc.CategoryId))
            .ToList();

        if (productCategoriesToRemove.Count > 0)
        {
            repository.RemoveProductCategoriesRange(productCategoriesToRemove);
            foreach (var productCategory in productCategoriesToRemove)
                product.ProductCategories.Remove(productCategory);
        }

        foreach (var categoryId in incomingCategoryIds)
        {
            CategoryPriceInputDto? cp = null;
            priceMap?.TryGetValue(categoryId, out cp);
            var existing = product.ProductCategories.FirstOrDefault(pc => pc.CategoryId == categoryId);
            if (existing is not null)
            {
                existing.Price = cp?.Price;
                existing.SurchargeReason = string.IsNullOrWhiteSpace(cp?.SurchargeReason) ? null : cp.SurchargeReason.Trim();
                continue;
            }

            product.ProductCategories.Add(new ProductCategory
            {
                ProductId = product.Id,
                CategoryId = categoryId,
                Price = cp?.Price,
                SurchargeReason = string.IsNullOrWhiteSpace(cp?.SurchargeReason) ? null : cp.SurchargeReason.Trim()
            });
        }
    }

    private static void SyncProductCollections(Product product, List<Guid> requestCollectionIds, IProductRepository repository)
    {
        var incomingCollectionIds = requestCollectionIds
            .Distinct()
            .ToHashSet();

        var productCollectionsToRemove = product.ProductCollections
            .Where(pc => !incomingCollectionIds.Contains(pc.CollectionId))
            .ToList();

        if (productCollectionsToRemove.Count > 0)
        {
            repository.RemoveProductCollectionsRange(productCollectionsToRemove);
            foreach (var productCollection in productCollectionsToRemove)
                product.ProductCollections.Remove(productCollection);
        }

        foreach (var collectionId in incomingCollectionIds)
        {
            if (product.ProductCollections.Any(pc => pc.CollectionId == collectionId))
                continue;

            product.ProductCollections.Add(new ProductCollection
            {
                ProductId = product.Id,
                CollectionId = collectionId,
            });
        }
    }

    private static void ApplyCollections(Product product, List<Guid> collectionIds)
    {
        foreach (var collectionId in collectionIds.Distinct())
        {
            product.ProductCollections.Add(new ProductCollection
            {
                ProductId = product.Id,
                CollectionId = collectionId,
            });
        }
    }

    /// <summary>
    /// Resuelve los estilos solicitados contra el catálogo y valida que existan y estén activos.
    /// Devuelve los estilos en el orden del catálogo (DisplayOrder) para una salida estable.
    /// </summary>
    private async Task<List<Style>> ResolveStylesAsync(List<Guid>? styleIds)
    {
        var distinctIds = (styleIds ?? new List<Guid>()).Distinct().ToList();

        if (distinctIds.Count == 0)
            return new List<Style>();

        var styles = await _styleRepository.GetByIdsAsync(distinctIds);
        var found = styles.Select(s => s.Id).ToHashSet();

        var missing = distinctIds.Where(id => !found.Contains(id)).ToList();
        if (missing.Count > 0)
            throw new AppException($"Los estilos seleccionados no existen: {string.Join(", ", missing)}.", 400);

        var inactive = styles.Where(s => !s.IsActive).Select(s => s.Name).ToList();
        if (inactive.Count > 0)
            throw new AppException($"Los estilos seleccionados están inactivos: {string.Join(", ", inactive)}.", 400);

        return styles;
    }

    private sealed record StylePriceSet(decimal? Price, decimal? PriceHombre, decimal? PriceMujer);

    private static Dictionary<Guid, StylePriceSet> BuildStylePriceMap(List<StylePriceInputDto>? stylePrices) =>
        (stylePrices ?? new List<StylePriceInputDto>())
            .Where(sp => sp.StyleId != Guid.Empty)
            .GroupBy(sp => sp.StyleId)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var first = g.First();
                    return new StylePriceSet(
                        first.Price is > 0 ? first.Price : null,
                        first.PriceHombre is > 0 ? first.PriceHombre : null,
                        first.PriceMujer is > 0 ? first.PriceMujer : null
                    );
                }
            );

    private static void ApplyStyles(Product product, IEnumerable<Style> styles, Dictionary<Guid, StylePriceSet> priceMap)
    {
        foreach (var style in styles)
        {
            priceMap.TryGetValue(style.Id, out var customPrices);
            product.ProductStyles.Add(new ProductStyle
            {
                ProductId = product.Id,
                StyleId = style.Id,
                Style = style,
                Price = customPrices?.Price,
                PriceHombre = customPrices?.PriceHombre,
                PriceMujer = customPrices?.PriceMujer,
            });
        }
    }

    private async Task ApplyStylesAsync(Product product, List<Guid>? styleIds, List<StylePriceInputDto>? stylePrices = null)
    {
        var priceMap = BuildStylePriceMap(stylePrices);
        var effectiveIds = (styleIds ?? new List<Guid>())
            .Concat(priceMap.Keys)
            .Distinct()
            .ToList();

        var styles = await ResolveStylesAsync(effectiveIds);
        ApplyStyles(product, styles, priceMap);
    }

    /// <summary>
    /// Reemplaza el conjunto de estilos del producto y sus precios personalizados: siempre sincroniza,
    /// de modo que una lista vacía en el request limpia los estilos previamente guardados.
    /// </summary>
    private async Task SyncStylesAsync(Product product, List<Guid>? styleIds, List<StylePriceInputDto>? stylePrices = null)
    {
        var priceMap = BuildStylePriceMap(stylePrices);
        var effectiveIds = (styleIds != null && styleIds.Count > 0)
            ? styleIds
            : priceMap.Keys.ToList();

        var styles = await ResolveStylesAsync(effectiveIds);
        var incomingIds = styles.Select(s => s.Id).ToHashSet();

        var toRemove = product.ProductStyles
            .Where(ps => !incomingIds.Contains(ps.StyleId))
            .ToList();

        foreach (var productStyle in toRemove)
            product.ProductStyles.Remove(productStyle);

        foreach (var existing in product.ProductStyles)
        {
            if (priceMap.TryGetValue(existing.StyleId, out var customPrices))
            {
                existing.Price = customPrices.Price;
                existing.PriceHombre = customPrices.PriceHombre;
                existing.PriceMujer = customPrices.PriceMujer;
            }
            else if (stylePrices != null)
            {
                existing.Price = null;
                existing.PriceHombre = null;
                existing.PriceMujer = null;
            }
        }

        var currentIds = product.ProductStyles.Select(ps => ps.StyleId).ToHashSet();

        foreach (var style in styles.Where(s => !currentIds.Contains(s.Id)))
        {
            priceMap.TryGetValue(style.Id, out var customPrices);
            product.ProductStyles.Add(new ProductStyle
            {
                ProductId = product.Id,
                StyleId = style.Id,
                Style = style,
                Price = customPrices?.Price,
                PriceHombre = customPrices?.PriceHombre,
                PriceMujer = customPrices?.PriceMujer,
            });
        }
    }

    private static ProductPublicListDto ToPublicListDto(Product p)
    {
        var categories = GetCategorySummaries(p);
        var primaryStyle = GetPrimaryStyleName(p);

        return new ProductPublicListDto(
            p.Id,
            p.Name,
            p.Slug,
            GetCategoryName(categories),
            categories.Select(c => c.Id).ToList(),
            categories,
            p.BasePrice,
            p.Images.OrderBy(i => i.Order).Select(i => i.Url).FirstOrDefault(),
            p.Images.OrderBy(i => i.Order).Select(i => i.Url).ToList(),
            p.Variants.Any(v => v.IsAvailable && v.Stock > 0),
            p.Variants.Select(v => v.Size).Distinct().ToList(),
            p.Variants.Select(v => new ProductPublicColorDto(v.ColorName, v.ColorHex)).DistinctBy(c => c.Name).ToList(),
            primaryStyle,
            GetPrimaryStylePrice(p, primaryStyle)
        );
    }

    private static ProductPublicDetailDto ToPublicDetailDto(Product p)
    {
        var categories = GetCategorySummaries(p);
        var imageDetails = p.Images
            .OrderBy(i => i.Order)
            .Select(i => new ProductImageDto(i.Id, i.Url, i.Order, i.ColorHex, i.ColorName))
            .ToList();

        var styles = GetEffectiveProductStyles(p);

        var materials = p.Variants
            .Select(v => v.MaterialName)
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(m => m!)
            .Distinct()
            .ToList();

        return new ProductPublicDetailDto(
            p.Id,
            p.Name,
            p.Slug,
            p.Description,
            p.BasePrice,
            GetCategoryName(categories),
            categories.Select(c => (Guid?)c.Id).FirstOrDefault(),
            categories.Select(c => c.Id).ToList(),
            categories,
            p.Images.OrderBy(i => i.Order).Select(i => i.Url).ToList(),
            p.Variants.Select(v => v.Size).Distinct().ToList(),
            p.Variants
                .Select(v => new ProductColorPublicDto(v.ColorName, v.ColorHex))
                .DistinctBy(c => c.Name)
                .ToList(),
            p.Variants
                .Select(v => new ProductPublicVariantDto(v.Size, v.ColorName, v.ColorHex, v.IsAvailable && v.Stock > 0, v.Stock, v.Price, v.StyleName, v.MaterialName))
                .ToList(),
            p.Variants.Any(v => v.IsAvailable && v.Stock > 0),
            p.AllowCustomization,
            p.DeliveryTime,
            p.SeoTitle,
            p.SeoDescription,
            p.SeoSocialImageUrl,
            p.SeoAltText,
            p.ProductCollections.Select(pc => pc.CollectionId).ToList(),
            imageDetails,
            styles,
            p.ProductStyles
                .Where(ps => ps.Style is not null && ps.Style.IsActive)
                .Select(ps => ps.StyleId)
                .Distinct()
                .ToList(),
            materials,
            p.CustomizationModel?.AssignedOptions.Select(a => a.OptionId).Distinct().ToList()
                ?? new List<Guid>(),
            GetEffectiveStyleDetails(p)
        );
    }

    private static ProductResponseDto ToDto(Product p, List<Season>? seasons = null)
    {
        var primarySku = p.Variants.FirstOrDefault()?.Sku ?? (p.Id != Guid.Empty ? $"MP-{p.Id.ToString()[..4].ToUpper()}" : "MP-000");
        var totalStock = p.Variants.Sum(v => v.Stock);
        var imageUrl = p.Images.OrderBy(i => i.Order).Select(i => i.Url).FirstOrDefault();
        var categories = GetCategorySummaries(p);

        string seasonName = "Otoño - Invierno";
        if (seasons != null && p.ProductCollections.Any())
        {
            var collIds = p.ProductCollections.Select(pc => pc.CollectionId).ToHashSet();
            var matchedSeason = seasons.FirstOrDefault(s => collIds.Contains(s.CollectionId));
            if (matchedSeason != null)
            {
                seasonName = matchedSeason.Name;
            }
        }

        var imageDetails = p.Images
            .OrderBy(i => i.Order)
            .Select(i => new ProductImageDto(i.Id, i.Url, i.Order, i.ColorHex, i.ColorName))
            .ToList();

        return new ProductResponseDto(
            p.Id,
            p.Name,
            p.Slug,
            categories.Select(c => (Guid?)c.Id).FirstOrDefault(),
            GetCategoryName(categories),
            categories.Select(c => c.Id).ToList(),
            categories,
            p.Description,
            p.BasePrice, p.Status.ToString(), p.FeaturedHome, p.AllowCustomization, p.DeliveryTime,
            p.SeoTitle, p.SeoDescription, p.SeoSlug, p.SeoSocialImageUrl, p.SeoAltText,
            p.Images.OrderBy(i => i.Order).Select(i => i.Url).ToList(),
            p.Variants.Select(v => new ProductVariantResponseDto(v.Id, v.Size, v.ColorName, v.ColorHex, v.Sku, v.Stock, v.IsAvailable, v.Price, v.ImageUrl, v.StyleName, v.MaterialName)).ToList(),
            p.ProductCollections.Select(pc => pc.CollectionId).ToList(),
            p.ProductStyles
                .Where(ps => ps.Style is not null)
                .Select(ps => ps.StyleId)
                .Distinct()
                .ToList(),
            p.CreatedAt,
            primarySku,
            totalStock,
            seasonName,
            imageUrl,
            imageDetails,
            p.CustomizationModelId,
            p.CustomizationModel?.AssignedOptions.Select(a => a.OptionId).Distinct().ToList()
                ?? new List<Guid>(),
            GetEffectiveProductStyles(p),
            GetEffectiveStyleDetails(p)
        );
    }

    private static List<CategorySummaryDto> GetCategorySummaries(Product product) =>
        product.ProductCategories
            .Where(pc => pc.Category is not null)
            .Select(pc => new CategorySummaryDto(
                pc.CategoryId,
                pc.Category.Name,
                pc.Category.Slug,
                pc.Category.DefaultPrice,
                pc.Category.SurchargeReason,
                pc.Price,
                pc.SurchargeReason
            ))
            .DistinctBy(c => c.Id)
            .OrderBy(c => c.Name)
            .ToList();

    private static string GetCategoryName(List<CategorySummaryDto> categories) =>
        categories.Count == 0
            ? "Pijamas de mujer"
            : string.Join(", ", categories.Select(c => c.Name));

    /// <summary>
    /// Resuelve los estilos legítimos del producto garantizando que provengan
    /// de los estilos asignados en ProductStyles y/o presentes en las variantes reales,
    /// evitando la exposición de estilos no asignados o inyectados por migraciones masivas.
    /// </summary>
    private static List<string> GetEffectiveProductStyles(Product p)
    {
        var linkedStyles = p.ProductStyles
            .Where(ps => ps.Style is not null && ps.Style.IsActive)
            .OrderBy(ps => ps.Style.DisplayOrder)
            .Select(ps => ps.Style.Name)
            .Distinct()
            .ToList();

        var variantStyleNames = p.Variants
            .Select(v => v.StyleName)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (linkedStyles.Count > 0)
        {
            if (variantStyleNames.Count > 0)
            {
                var matching = linkedStyles.Where(s => variantStyleNames.Contains(s)).ToList();
                return matching.Count > 0 ? matching : linkedStyles;
            }

            return linkedStyles;
        }

        return variantStyleNames.ToList();
    }

    /// <summary>
    /// Estilo fijo predominante del producto. Prioriza la línea de Adultos sobre la Infantil
    /// en los estilos legítimos del producto y usa StyleName de las variantes como respaldo.
    /// </summary>
    private static string? GetPrimaryStyleName(Product product)
    {
        var effectiveStyles = GetEffectiveProductStyles(product);

        if (effectiveStyles.Count > 0)
        {
            return effectiveStyles
                .OrderBy(s => s.Contains("Infantil", StringComparison.OrdinalIgnoreCase) || s.Contains("Niño", StringComparison.OrdinalIgnoreCase) || s.Contains("Bebé", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .FirstOrDefault();
        }

        return product.Variants
            .Where(v => !string.IsNullOrWhiteSpace(v.StyleName))
            .OrderBy(v => v.StyleName!.Contains("Infantil", StringComparison.OrdinalIgnoreCase) || v.StyleName.Contains("Niño", StringComparison.OrdinalIgnoreCase) || v.StyleName.Contains("Bebé", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .Select(v => v.StyleName)
            .FirstOrDefault();
    }

    private static List<ProductStyleSummaryDto> GetEffectiveStyleDetails(Product product)
    {
        var effectiveNames = GetEffectiveProductStyles(product)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return product.ProductStyles
            .Where(ps => ps.Style is not null && ps.Style.IsActive && (effectiveNames.Count == 0 || effectiveNames.Contains(ps.Style.Name)))
            .OrderBy(ps => ps.Style.DisplayOrder)
            .Select(ps => new ProductStyleSummaryDto(ps.StyleId, ps.Style.Name, ps.Price, ps.PriceHombre, ps.PriceMujer))
            .DistinctBy(s => s.StyleId)
            .ToList();
    }

    private static decimal? GetPrimaryStylePrice(Product product, string? primaryStyleName)
    {
        if (string.IsNullOrWhiteSpace(primaryStyleName)) return null;
        var matched = product.ProductStyles
            .Where(ps => ps.Style is not null && ps.Style.IsActive)
            .FirstOrDefault(ps => string.Equals(ps.Style.Name.Trim(), primaryStyleName.Trim(), StringComparison.OrdinalIgnoreCase));

        if (matched is null) return null;
        return matched.Price ?? matched.PriceMujer ?? matched.PriceHombre;
    }
}
