using Maros.Application.Common;
using Maros.Application.DTOs.Products;
using Maros.Application.Interfaces;
using Maros.Application.Services;
using Maros.Domain.Entities;
using Maros.Domain.Interfaces;
using Moq;
using Xunit;

namespace Maros.Application.Tests.Services;

public class ProductServiceTests
{
    private readonly Mock<IProductRepository> _productRepository = new();
    private readonly Mock<ICategoryRepository> _categoryRepository = new();
    private readonly Mock<ISeasonRepository> _seasonRepository = new();
    private readonly Mock<IStyleRepository> _styleRepository = new();
    private readonly Mock<IPaginationService> _paginationService = new();
    private readonly ProductService _sut;

    public ProductServiceTests()
    {
        _sut = new ProductService(
            _productRepository.Object,
            _categoryRepository.Object,
            _seasonRepository.Object,
            _styleRepository.Object,
            _paginationService.Object);
    }

    [Fact]
    public async Task CreateAsync_SkuDuplicadoDentroDelMismoRequest_LanzaAppException()
    {
        var category = new Category { Id = Guid.NewGuid() };
        _categoryRepository.Setup(r => r.GetByIdAsync(category.Id)).ReturnsAsync(category);

        var request = new ProductCreateDto
        {
            Name = "Pijama Test",
            CategoryIds = new List<Guid> { category.Id },
            Description = "Descripción",
            BasePrice = 100000,
            Status = "Activo",
            FeaturedHome = false,
            AllowCustomization = true,
            DeliveryTime = "5-7 días",
            SeoTitle = "SEO",
            SeoDescription = "SEO desc",
            ImageUrls = new List<string>(),
            Variants = new List<ProductVariantInputDto>
            {
                new("S", "Beige", "#EFE8D8", "SKU-REPETIDO", 5, null, null),
                new("M", "Beige", "#EFE8D8", "SKU-REPETIDO", 5, null, null), // mismo SKU, dos veces
            },
            CollectionIds = new List<Guid>()
        };

        var ex = await Assert.ThrowsAsync<AppException>(() => _sut.CreateAsync(request));
        Assert.Contains("repetido", ex.Message);
    }

    [Fact]
    public async Task CreateAsync_SkuYaExisteEnOtroProducto_LanzaAppException409()
    {
        var category = new Category { Id = Guid.NewGuid() };
        _categoryRepository.Setup(r => r.GetByIdAsync(category.Id)).ReturnsAsync(category);
        // La validación masiva resuelve existentes con una sola consulta IN.
        _productRepository
            .Setup(r => r.GetExistingSkusAsync(It.IsAny<IEnumerable<string>>(), null))
            .ReturnsAsync(new HashSet<string> { "SKU-EXISTENTE" });

        var request = new ProductCreateDto
        {
            Name = "Pijama Test",
            CategoryIds = new List<Guid> { category.Id },
            Description = "Descripción",
            BasePrice = 100000,
            Status = "Activo",
            FeaturedHome = false,
            AllowCustomization = true,
            DeliveryTime = "5-7 días",
            SeoTitle = "SEO",
            SeoDescription = "SEO desc",
            ImageUrls = new List<string>(),
            Variants = new List<ProductVariantInputDto> { new("S", "Beige", "#EFE8D8", "SKU-EXISTENTE", 5, null, null) },
            CollectionIds = new List<Guid>()
        };

        var ex = await Assert.ThrowsAsync<AppException>(() => _sut.CreateAsync(request));
        Assert.Equal(409, ex.StatusCode);
    }

    [Fact]
    public async Task CreateAsync_CategoriaInexistente_LanzaAppException400()
    {
        _categoryRepository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>())).ReturnsAsync((Category?)null);

        var request = new ProductCreateDto
        {
            Name = "Pijama Test",
            CategoryIds = new List<Guid> { Guid.NewGuid() },
            Description = "Descripción",
            BasePrice = 100000,
            Status = "Activo",
            FeaturedHome = false,
            AllowCustomization = true,
            DeliveryTime = "5-7 días",
            SeoTitle = "SEO",
            SeoDescription = "SEO desc",
            ImageUrls = new List<string>(),
            Variants = new List<ProductVariantInputDto>(),
            CollectionIds = new List<Guid>()
        };

        var ex = await Assert.ThrowsAsync<AppException>(() => _sut.CreateAsync(request));
        Assert.Equal(400, ex.StatusCode);
    }

    [Fact]
    public async Task CreateAsync_SkuDuplicadoCaseInsensitiveDentroDelMismoRequest_LanzaAppException()
    {
        var category = new Category { Id = Guid.NewGuid(), Name = "Pijamas" };
        _categoryRepository.Setup(r => r.GetByIdAsync(category.Id)).ReturnsAsync(category);

        var request = new ProductCreateDto
        {
            Name = "Pijama Test",
            CategoryIds = new List<Guid> { category.Id },
            Description = "Descripción",
            BasePrice = 100000,
            Status = "Activo",
            FeaturedHome = false,
            AllowCustomization = true,
            DeliveryTime = "5-7 días",
            SeoTitle = "SEO",
            SeoDescription = "SEO desc",
            ImageUrls = new List<string>(),
            Variants = new List<ProductVariantInputDto>
            {
                new("S", "Beige", "#EFE8D8", "sku-dup-1", 5, null, null),
                new("M", "Beige", "#EFE8D8", "SKU-DUP-1", 5, null, null),
            },
            CollectionIds = new List<Guid>()
        };

        var ex = await Assert.ThrowsAsync<AppException>(() => _sut.CreateAsync(request));
        Assert.Equal(400, ex.StatusCode);
        Assert.Contains("repetido", ex.Message);
    }

    [Fact]
    public async Task CreateAsync_SkuYaExisteCaseInsensitiveEnOtroProducto_LanzaAppException409()
    {
        var category = new Category { Id = Guid.NewGuid(), Name = "Pijamas" };
        _categoryRepository.Setup(r => r.GetByIdAsync(category.Id)).ReturnsAsync(category);
        _productRepository
            .Setup(r => r.GetExistingSkusAsync(It.IsAny<IEnumerable<string>>(), null))
            .ReturnsAsync(new HashSet<string> { "SKU-EXISTENTE" });

        var request = new ProductCreateDto
        {
            Name = "Pijama Test",
            CategoryIds = new List<Guid> { category.Id },
            Description = "Descripción",
            BasePrice = 100000,
            Status = "Activo",
            FeaturedHome = false,
            AllowCustomization = true,
            DeliveryTime = "5-7 días",
            SeoTitle = "SEO",
            SeoDescription = "SEO desc",
            ImageUrls = new List<string>(),
            Variants = new List<ProductVariantInputDto> { new("S", "Beige", "#EFE8D8", "sku-existente", 5, null, null) },
            CollectionIds = new List<Guid>()
        };

        var ex = await Assert.ThrowsAsync<AppException>(() => _sut.CreateAsync(request));
        Assert.Equal(409, ex.StatusCode);
    }

    [Fact]
    public async Task CreateAsync_MultiplesVariantesSinSkuConColisiones_GeneraTodosSkusUnicos()
    {
        var category = new Category { Id = Guid.NewGuid(), Name = "Pijamas" };
        _categoryRepository.Setup(r => r.GetByIdAsync(category.Id)).ReturnsAsync(category);
        _productRepository
            .Setup(r => r.GetSkusStartingWithAsync(It.IsAny<string>(), null))
            .ReturnsAsync(new HashSet<string>());
        _productRepository
            .Setup(r => r.SlugExistsAsync(It.IsAny<string>(), null))
            .ReturnsAsync(false);

        Product? savedProduct = null;
        _productRepository
            .Setup(r => r.AddAsync(It.IsAny<Product>()))
            .Callback<Product>(p => savedProduct = p)
            .Returns(Task.CompletedTask);
        _productRepository
            .Setup(r => r.GetByIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync(() => savedProduct);
        _seasonRepository
            .Setup(r => r.GetAllAsync())
            .ReturnsAsync(new List<Season>());

        var request = new ProductCreateDto
        {
            Name = "Set Luna",
            CategoryIds = new List<Guid> { category.Id },
            Description = "Descripción",
            BasePrice = 100000,
            Status = "Activo",
            FeaturedHome = false,
            AllowCustomization = true,
            DeliveryTime = "5-7 días",
            SeoTitle = "SEO",
            SeoDescription = "SEO desc",
            ImageUrls = new List<string>(),
            Variants = new List<ProductVariantInputDto>
            {
                new("M", "Azul Rey", "#0011AA", "", 10, null, null, "Short - Camiseta (Hombre / Mujer)", "Satín"),
                new("M", "Azul Rojo", "#0011AA", "", 10, null, null, "Short - Camiseta (Hombre / Mujer)", "Satín"),
                new("M", "Azul Rey", "#0011AA", "", 10, null, null, "Pantalón - Camiseta (Hombre / Mujer)", "Satín"),
                new("M", "Azul Rey", "#0011AA", "", 10, null, null, "Short - Camiseta (Hombre / Mujer)", "Algodón"),
            },
            CollectionIds = new List<Guid>()
        };

        await _sut.CreateAsync(request);

        Assert.NotNull(savedProduct);
        Assert.Equal(4, savedProduct!.Variants.Count);
        var skus = savedProduct.Variants.Select(v => v.Sku).ToList();
        Assert.Equal(4, skus.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(skus, sku => Assert.InRange(sku.Length, 1, SkuGenerator.MaxSkuLength));
    }

    [Fact]
    public void SkuGenerator_EstilosYMaterialesDistintos_ProducenSkusDistintos()
    {
        var skuShort = SkuGenerator.Build(new SkuGenerator.SkuInput("Pijamas", "Set Luna", "M", "Rojo", "Short - Blusa (Mujer)", "Satín"));
        var skuPant = SkuGenerator.Build(new SkuGenerator.SkuInput("Pijamas", "Set Luna", "M", "Rojo", "Pantalón - Blusa (Mujer)", "Satín"));
        var skuAlg = SkuGenerator.Build(new SkuGenerator.SkuInput("Pijamas", "Set Luna", "M", "Rojo", "Short - Blusa (Mujer)", "Algodón"));

        Assert.NotEqual(skuShort, skuPant);
        Assert.NotEqual(skuShort, skuAlg);
        Assert.NotEqual(skuPant, skuAlg);
    }

    [Fact]
    public void SkuGenerator_BatchAllocator_ResuelveColisionesYRespetaReservados()
    {
        var input = new SkuGenerator.SkuInput("Pijamas", "Set Luna", "M", "Azul Rey", "Short - Camiseta (Hombre / Mujer)", null);
        var baseSku = SkuGenerator.Build(input);
        var reserved = new[] { baseSku.ToLowerInvariant() };
        var allocator = new SkuGenerator.BatchAllocator(reserved);

        var first = allocator.Allocate(input);
        var second = allocator.Allocate(input);

        Assert.Equal($"{baseSku}-01", first);
        Assert.Equal($"{baseSku}-02", second);
        Assert.True(first.Length <= SkuGenerator.MaxSkuLength);
        Assert.True(second.Length <= SkuGenerator.MaxSkuLength);
    }
}
