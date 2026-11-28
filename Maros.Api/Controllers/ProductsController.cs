using Maros.Application.DTOs.Products;
using Maros.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Maros.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ProductsController : ControllerBase
{
    private readonly IProductService _productService;

    public ProductsController(IProductService productService)
    {
        _productService = productService;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] ProductQueryParams query)
    {
        var products = await _productService.GetAllAsync(query);
        return Ok(products);
    }

    [HttpGet("metrics")]
    public async Task<IActionResult> GetMetrics()
    {
        var metrics = await _productService.GetMetricsAsync();
        return Ok(metrics);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var product = await _productService.GetByIdAsync(id);
        return Ok(product);
    }

    [HttpGet("featured-catalog")]
    public async Task<IActionResult> GetFeaturedCatalog()
    {
        var selection = await _productService.GetFeaturedCatalogSelectionAsync();
        return Ok(selection);
    }

    [HttpPut("featured-catalog")]
    [Authorize(Policy = "RequireEditorOrAdmin")]
    public async Task<IActionResult> SetFeaturedCatalog([FromBody] SetFeaturedCatalogRequest request)
    {
        var selection = await _productService.SetFeaturedCatalogAsync(request.ProductIds);
        return Ok(selection);
    }

    [HttpGet("featured-home")]
    public async Task<IActionResult> GetFeaturedHome()
    {
        var selection = await _productService.GetFeaturedHomeSelectionAsync();
        return Ok(selection);
    }

    [HttpPut("featured-home")]
    [Authorize(Policy = "RequireEditorOrAdmin")]
    public async Task<IActionResult> SetFeaturedHome([FromBody] SetFeaturedHomeRequest request)
    {
        var selection = await _productService.SetFeaturedHomeAsync(request.ProductIds);
        return Ok(selection);
    }

    [HttpPatch("{id:guid}/featured-home")]
    [Authorize(Policy = "RequireEditorOrAdmin")]
    public async Task<IActionResult> ToggleFeaturedHome(Guid id, [FromBody] ToggleFeaturedHomeRequest request)
    {
        var updated = await _productService.ToggleFeaturedHomeAsync(id, request.FeaturedHome, request.Order);
        return Ok(updated);
    }

    [HttpPost]
    [Authorize(Policy = "RequireEditorOrAdmin")]
    public async Task<IActionResult> Create([FromBody] ProductCreateDto request)
    {
        var created = await _productService.CreateAsync(request);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = "RequireEditorOrAdmin")]
    public async Task<IActionResult> Update(Guid id, [FromBody] ProductUpdateDto request)
    {
        var updated = await _productService.UpdateAsync(id, request);
        return Ok(updated);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = "RequireEditorOrAdmin")]
    public async Task<IActionResult> Remove(Guid id)
    {
        await _productService.RemoveAsync(id);
        return NoContent();
    }
}