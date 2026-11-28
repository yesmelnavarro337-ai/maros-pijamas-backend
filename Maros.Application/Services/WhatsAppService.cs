using System.Text;
using Maros.Application.Common;
using Maros.Application.DTOs.Quotations;
using Maros.Application.DTOs.WhatsApp;
using Maros.Application.Interfaces;
using Maros.Domain.Entities;
using Maros.Domain.Enums;
using Maros.Domain.Interfaces;

namespace Maros.Application.Services;

public class WhatsAppService : IWhatsAppService
{
    /// <summary>
    /// Respaldo del número oficial de la tienda por si la configuración está vacía.
    /// Coincide con el default de <see cref="SiteSettings.WhatsappNumber"/>.
    /// </summary>
    private const string DefaultStorePhone = "573013169974";

    private readonly IQuotationRepository _quotationRepository;
    private readonly ISiteSettingsRepository _siteSettingsRepository;

    public WhatsAppService(IQuotationRepository quotationRepository, ISiteSettingsRepository siteSettingsRepository)
    {
        _quotationRepository = quotationRepository;
        _siteSettingsRepository = siteSettingsRepository;
    }

    public async Task<WhatsAppMessageResponseDto> BuildMessageForQuotationAsync(Guid quotationId, QuotationCreateDto? request = null)
    {
        var quotation = await _quotationRepository.GetByIdAsync(quotationId)
            ?? throw new AppException("Cotización no encontrada.", 404);

        if (quotation.Customer is null)
            throw new AppException("La cotización no tiene un cliente asociado.", 400);

        var settings = await _siteSettingsRepository.GetAsync();

        var message = BuildMessageText(quotation, request);

        // El chat se abre con la tienda oficial: el teléfono del cliente viaja
        // únicamente como dato dentro del cuerpo del mensaje.
        var storePhone = NormalizeStorePhone(settings?.WhatsappNumber);
        var link = $"https://wa.me/{storePhone}?text={Uri.EscapeDataString(message)}";

        return new WhatsAppMessageResponseDto(quotation.Customer.Phone, message, link);
    }

    private static string BuildMessageText(Quotation quotation, QuotationCreateDto? request = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Hola Maro's Pijamas, acabo de enviar una solicitud de cotización en la web.");
        sb.AppendLine($"Cliente: {quotation.Customer!.Name}");
        sb.AppendLine($"Teléfono: {quotation.Customer.Phone}");
        if (!string.IsNullOrWhiteSpace(quotation.Customer.City))
        {
            sb.AppendLine($"Ciudad: {quotation.Customer.City}");
        }
        sb.Append("Detalle:");

        decimal totalEstimated = 0m;
        var itemList = quotation.Items.ToList();

        for (var i = 0; i < itemList.Count; i++)
        {
            var item = itemList[i];
            var requestItem = request?.Items != null && i < request.Items.Count ? request.Items[i] : null;

            var productName = item.Product?.Name ?? "Producto personalizado";

            // Priorizar el estilo real seleccionado enviado desde el frontend, o guardado en notas, o resolverlo del producto
            var variantStyleNames = item.Product?.Variants
                .Select(v => v.StyleName)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var chosenStyle = !string.IsNullOrWhiteSpace(requestItem?.StyleName)
                ? requestItem.StyleName.Trim()
                : TryExtractStyleFromNotes(quotation.Notes, i)
                  ?? item.Product?.ProductStyles
                    .Where(ps => ps.Style != null && ps.Style.IsActive)
                    .Where(ps => variantStyleNames.Count == 0 || variantStyleNames.Contains(ps.Style.Name))
                    .OrderBy(ps => ps.Style?.Line == StyleLine.Adulto ? 0 : 1)
                    .ThenBy(ps => ps.Style?.DisplayOrder)
                    .Select(ps => ps.Style?.Name)
                    .FirstOrDefault()
                  ?? item.Product?.Variants
                    .Where(v => !string.IsNullOrWhiteSpace(v.StyleName))
                    .OrderBy(v => v.StyleName!.Contains("Infantil", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                    .Select(v => v.StyleName)
                    .FirstOrDefault();

            var calc = QuotationPriceCalculator.CalculateItemPrice(item, chosenStyle);

            // Si el cliente envió el precio calculado exacto de la interfaz, respetarlo
            var unitPrice = (requestItem?.UnitPrice.HasValue == true && requestItem.UnitPrice.Value > 0)
                ? requestItem.UnitPrice.Value
                : calc.UnitPrice;

            var lineTotal = (requestItem?.TotalPrice.HasValue == true && requestItem.TotalPrice.Value > 0)
                ? requestItem.TotalPrice.Value
                : (unitPrice * Math.Max(1, item.Quantity));

            totalEstimated += lineTotal;

            var details = new List<string>();

            if (!string.IsNullOrWhiteSpace(chosenStyle))
                details.Add($"Estilo: {chosenStyle}");

            if (!string.IsNullOrWhiteSpace(item.Size))
                details.Add($"Talla: {item.Size}");

            foreach (var opt in item.SelectedOptions)
            {
                details.Add($"{opt.CustomizationOption.CatalogType}: {opt.CustomizationOption.Name}");
            }

            if (!string.IsNullOrWhiteSpace(item.EmbroideryText))
                details.Add($"Bordado: \"{item.EmbroideryText}\"");

            sb.AppendLine();
            sb.Append($"- {productName} x{item.Quantity}");
            if (details.Count > 0)
                sb.Append($" ({string.Join(" · ", details)})");

            sb.AppendLine();
            sb.Append($"  Valor unitario: ${unitPrice:N0} COP | Cantidad: {item.Quantity} unidades | Subtotal: ${lineTotal:N0} COP{calc.BreakdownNote}");
        }

        if (totalEstimated > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"VALOR ESTIMADO TOTAL: ${totalEstimated:N0} COP");
        }

        if (!string.IsNullOrWhiteSpace(quotation.Notes))
        {
            sb.AppendLine();
            sb.Append($"Notas: {quotation.Notes}");
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Normaliza el número oficial de la tienda a dígitos con código de país.
    /// Acepta formatos como "+57 301 316 9974" o el local "3013169974".
    /// </summary>
    private static string NormalizeStorePhone(string? phone)
    {
        var digits = new string((phone ?? string.Empty).Where(char.IsDigit).ToArray());
        if (digits.Length == 0) return DefaultStorePhone;
        // Móvil colombiano en formato local (10 dígitos, inicia en 3).
        if (digits.Length == 10 && digits.StartsWith('3')) return $"57{digits}";
        return digits;
    }

    private static string? TryExtractStyleFromNotes(string? notes, int itemIndex)
    {
        if (string.IsNullOrWhiteSpace(notes)) return null;

        var targetPrefix = $"[Ítem {itemIndex + 1}]";
        var lines = notes.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        foreach (var line in lines)
        {
            if (line.Contains(targetPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var match = System.Text.RegularExpressions.Regex.Match(line, @"Estilo:\s*([^|·\n\r]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    return match.Groups[1].Value.Trim();
                }
            }
        }

        var generalMatch = System.Text.RegularExpressions.Regex.Match(notes, @"Estilo:\s*([^|·\n\r]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (generalMatch.Success)
        {
            return generalMatch.Groups[1].Value.Trim();
        }

        return null;
    }
}
