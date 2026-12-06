using Maros.Application.Common;
using Maros.Application.Services;
using Maros.Domain.Entities;
using Maros.Domain.Interfaces;
using Moq;
using Xunit;

namespace Maros.Application.Tests.Services;

public class QuotationPriceCalculatorTests
{
    private static readonly DateTime PromoDate = new(2026, 11, 28, 17, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Infantil_SmallSize_AppliesClean5PercentDiscountWithoutPhantomSurcharge()
    {
        // Pijama infantil estilo Short (base $65.000) en talla pequeña "4"
        var category = new Category { Name = "Niños y Bebes" };
        var product = new Product
        {
            Name = "Pijama Infantil Short Estrellas",
            BasePrice = 65000m,
            ProductCategories = new List<ProductCategory>
            {
                new() { Category = category }
            }
        };

        var item = new QuotationItem
        {
            Product = product,
            Size = "4",
            Quantity = 2
        };

        var calculation = QuotationPriceCalculator.CalculateItemPrice(item, PromoDate);

        Assert.True(calculation.IsInfantil);
        Assert.Equal(65000m, calculation.BasePrice);
        Assert.Equal(3250m, calculation.DiscountAmount); // 5% de 65.000
        Assert.Equal(0m, calculation.SizeSurcharge); // No recargo de adulto
        Assert.Equal(61750m, calculation.UnitPrice); // 65.000 - 3.250 = 61.750
        Assert.Equal(123500m, calculation.LineTotal); // 61.750 * 2
    }

    [Fact]
    public void Infantil_YouthSize_NowHasNoSurcharge_SamePriceAsSmallSizes()
    {
        // Pijama infantil Pantalón MC (base $75.000) en talla juvenil "12"
        // Las tallas juveniles ya NO tienen recargo
        var category = new Category { Name = "Infantil" };
        var style = new Style { Name = "Pantalón - Camisa manga corta (Infantil)" };
        var product = new Product
        {
            Name = "Pijama Infantil Pantalón Nubes",
            BasePrice = 75000m,
            ProductCategories = new List<ProductCategory> { new() { Category = category } },
            ProductStyles = new List<ProductStyle> { new() { Style = style } }
        };

        var item = new QuotationItem
        {
            Product = product,
            Size = "12",
            Quantity = 1
        };

        var calculation = QuotationPriceCalculator.CalculateItemPrice(item, PromoDate);

        Assert.True(calculation.IsInfantil);
        Assert.Equal(75000m, calculation.BasePrice);
        Assert.Equal(3750m, calculation.DiscountAmount); // 5% de 75.000
        Assert.Equal(0m, calculation.SizeSurcharge); // Sin recargo
        Assert.Equal(71250m, calculation.UnitPrice); // 75.000 - 3.750 = 71.250
        Assert.Equal(71250m, calculation.LineTotal);
    }

    [Theory]
    [InlineData("XL", 10000)]
    [InlineData("2XL", 25000)]
    [InlineData("XXL", 25000)]
    [InlineData("3XL", 30000)]
    [InlineData("4XL", 30000)]
    public void Adult_LargeSizes_ApplyCorrectSurchargesWithoutYouthInterference(string size, decimal expectedSurcharge)
    {
        var category = new Category { Name = "Pijamas Dama" };
        var product = new Product
        {
            Name = "Pijama Pantalón Dama Seda",
            BasePrice = 115000m,
            ProductCategories = new List<ProductCategory> { new() { Category = category } }
        };

        var item = new QuotationItem
        {
            Product = product,
            Size = size,
            Quantity = 1
        };

        var calculation = QuotationPriceCalculator.CalculateItemPrice(item, PromoDate);

        Assert.False(calculation.IsInfantil);
        Assert.Equal(115000m, calculation.BasePrice);
        Assert.Equal(5750m, calculation.DiscountAmount); // 5% de 115.000
        Assert.Equal(expectedSurcharge, calculation.SizeSurcharge);
        Assert.Equal(115000m - 5750m + expectedSurcharge, calculation.UnitPrice);
    }

    [Theory]
    [InlineData("2026-11-26T23:59:59-05:00", false)]
    [InlineData("2026-11-27T00:00:00-05:00", true)]
    [InlineData("2026-11-29T23:59:59-05:00", true)]
    [InlineData("2026-11-30T00:00:00-05:00", false)]
    public void IsPromoActive_UsesBlackDaysWindowInBogotaTime(string instant, bool expected)
    {
        var date = DateTimeOffset.Parse(instant).UtcDateTime;

        Assert.Equal(expected, QuotationPriceCalculator.IsPromoActive(date));
    }

    [Fact]
    public void CalculateItemPrice_OutsideBlackDays_DoesNotApplyDiscount()
    {
        var product = new Product { Name = "Pijama Pantalón Dama Seda", BasePrice = 115000m };
        var item = new QuotationItem { Product = product, Size = "M", Quantity = 1 };
        var beforePromo = new DateTime(2026, 11, 26, 23, 59, 59, DateTimeKind.Utc);
        var afterPromo = new DateTime(2026, 11, 30, 6, 0, 1, DateTimeKind.Utc);

        var before = QuotationPriceCalculator.CalculateItemPrice(item, beforePromo);
        var after = QuotationPriceCalculator.CalculateItemPrice(item, afterPromo);

        Assert.Equal(0m, before.DiscountAmount);
        Assert.Equal(115000m, before.UnitPrice);
        Assert.Equal(0m, after.DiscountAmount);
        Assert.Equal(115000m, after.UnitPrice);
    }

    [Fact]
    public async Task WhatsAppService_BuildMessageForQuotation_IncludesUnitPricesAndTotalEstimated()
    {
        var quotationRepo = new Mock<IQuotationRepository>();
        var settingsRepo = new Mock<ISiteSettingsRepository>();

        var customer = new Customer
        {
            Name = "Carolina Gómez",
            Phone = "3001234567",
            City = "Medellín"
        };

        var category = new Category { Name = "Niños y Bebes" };
        var product = new Product
        {
            Name = "Pijama Niños Dinosaurio",
            BasePrice = 65000m,
            ProductCategories = new List<ProductCategory> { new() { Category = category } }
        };

        var quotationId = Guid.NewGuid();
        var quotation = new Quotation
        {
            Id = quotationId,
            Customer = customer,
            Items = new List<QuotationItem>
            {
                new()
                {
                    Product = product,
                    Size = "6",
                    Quantity = 2
                }
            }
        };

        quotationRepo.Setup(r => r.GetByIdAsync(quotationId)).ReturnsAsync(quotation);
        settingsRepo.Setup(r => r.GetAsync()).ReturnsAsync(new SiteSettings { WhatsappNumber = "573013169974" });

        var service = new WhatsAppService(quotationRepo.Object, settingsRepo.Object);
        var result = await service.BuildMessageForQuotationAsync(quotationId);

        Assert.NotNull(result);
        Assert.Contains("Carolina Gómez", result.Message);
        Assert.Contains("Medellín", result.Message);
        Assert.Contains("Valor unitario:", result.Message);
        Assert.Contains("Cantidad: 2 unidades", result.Message);
        Assert.Contains("VALOR ESTIMADO TOTAL:", result.Message);
        Assert.Contains("https://wa.me/573013169974", result.Link);
    }

    [Fact]
    public void PantalonCamiseta_HombreMujer_BasePriceIs75000_AndDiscountIs71250()
    {
        var category = new Category { Name = "Pijamas Dama" };
        var style = new Style { Name = "Pantalón - Camiseta (Hombre / Mujer)" };
        var product = new Product
        {
            Name = "Pijama Pantalón y Camiseta Mujer",
            BasePrice = 75000m,
            ProductCategories = new List<ProductCategory> { new() { Category = category } },
            ProductStyles = new List<ProductStyle> { new() { Style = style } }
        };

        var item = new QuotationItem
        {
            Product = product,
            Size = "M",
            Quantity = 1
        };

        var calc = QuotationPriceCalculator.CalculateItemPrice(item, style.Name, PromoDate);

        Assert.False(calc.IsInfantil);
        Assert.Equal(75000m, calc.BasePrice);
        Assert.Equal(3750m, calc.DiscountAmount); // 5% de 75.000
        Assert.Equal(71250m, calc.UnitPrice); // 75.000 - 3.750 = 71.250
        Assert.Equal(71250m, calc.LineTotal);
    }

    [Fact]
    public void PantalonCamiseta_Infantil_BasePriceIs65000_AndDiscountIs61750()
    {
        var category = new Category { Name = "Infantil" };
        var style = new Style { Name = "Pantalón - Camiseta (Infantil)" };
        var product = new Product
        {
            Name = "Pijama Pantalón y Camiseta Infantil",
            BasePrice = 65000m,
            ProductCategories = new List<ProductCategory> { new() { Category = category } },
            ProductStyles = new List<ProductStyle> { new() { Style = style } }
        };

        var item = new QuotationItem
        {
            Product = product,
            Size = "6",
            Quantity = 1
        };

        var calc = QuotationPriceCalculator.CalculateItemPrice(item, style.Name, PromoDate);

        Assert.True(calc.IsInfantil);
        Assert.Equal(65000m, calc.BasePrice);
        Assert.Equal(3250m, calc.DiscountAmount); // 5% de 65.000
        Assert.Equal(61750m, calc.UnitPrice); // 65.000 - 3.250 = 61.750
        Assert.Equal(61750m, calc.LineTotal);
    }

    [Fact]
    public void CustomStylePrice_PerProduct_OverridesDefaultStylePrice()
    {
        var category = new Category { Name = "Pijamas de mujer" };
        var style = new Style { Name = "Short - Camisa manga corta (Mujer)", IsActive = true };
        var product = new Product
        {
            Name = "Pijama Especial Satín",
            BasePrice = 85000m,
            ProductCategories = new List<ProductCategory> { new() { Category = category } },
            ProductStyles = new List<ProductStyle> { new() { Style = style, Price = 99000m } }
        };

        var item = new QuotationItem
        {
            Product = product,
            Size = "XL",
            Quantity = 1
        };

        var calc = QuotationPriceCalculator.CalculateItemPrice(item, style.Name, PromoDate);

        Assert.False(calc.IsInfantil);
        Assert.Equal(99000m, calc.BasePrice);
        Assert.Equal(4950m, calc.DiscountAmount); // 5% de 99.000
        Assert.Equal(10000m, calc.SizeSurcharge); // Recargo XL
        Assert.Equal(104050m, calc.UnitPrice); // (99.000 - 4.950) + 10.000
        Assert.Equal(104050m, calc.LineTotal);
    }

    [Fact]
    public void SharedGenderStyle_ShortCamiseta_AppliesDistinctHombreAndMujerPrices()
    {
        var category = new Category { Name = "Parejas" };
        var style = new Style { Name = "Short - Camiseta (Hombre / Mujer)", IsActive = true };
        var product = new Product
        {
            Name = "Pijama Parejas Algodón",
            BasePrice = 70000m,
            ProductCategories = new List<ProductCategory> { new() { Category = category } },
            ProductStyles = new List<ProductStyle>
            {
                new() { Style = style, PriceMujer = 72000m, PriceHombre = 78000m }
            }
        };

        var itemMujer = new QuotationItem { Product = product, Size = "M", Quantity = 1 };
        var itemHombre = new QuotationItem { Product = product, Size = "M", Quantity = 1 };

        var calcMujer = QuotationPriceCalculator.CalculateItemPrice(itemMujer, style.Name, PromoDate, "Mujer");
        var calcHombre = QuotationPriceCalculator.CalculateItemPrice(itemHombre, style.Name, PromoDate, "Hombre");

        Assert.Equal(72000m, calcMujer.BasePrice);
        Assert.Equal(68400m, calcMujer.UnitPrice); // 72.000 - 5% (3.600)
        Assert.Equal(78000m, calcHombre.BasePrice);
        Assert.Equal(74100m, calcHombre.UnitPrice); // 78.000 - 5% (3.900)
    }
}
