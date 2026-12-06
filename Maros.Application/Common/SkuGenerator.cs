using System.Text;
using System.Text.RegularExpressions;

namespace Maros.Application.Common;

/// <summary>
/// Motor de SKUs determinista y ultracompacto, espejo del generador del admin
/// (features/products/utils/sku-generator.ts):
///
///   [CAT]-[PROD]-[ESTILO]-[MAT_OPT]-[COL]-[TAL]-[SUFIJO_OPT]
///
/// Mismos datos de entrada producen el mismo SKU en cliente y servidor.
/// </summary>
public static partial class SkuGenerator
{
    public const int MaxSkuLength = 60;

    public record SkuInput(
        string? CategoryName,
        string? ProductName,
        string? Size,
        string? ColorName,
        string? StyleName,
        string? MaterialName
    );

    public static string Build(SkuInput input)
    {
        var parts = new List<string>(6)
        {
            CategoryCode(input.CategoryName),
            ProductCode(input.ProductName),
            StyleCode(input.StyleName),
        };

        var mat = MaterialCode(input.MaterialName);
        if (!string.IsNullOrEmpty(mat))
            parts.Add(mat);

        parts.Add(ColorCode(input.ColorName));
        parts.Add(SizeCode(input.Size));

        var raw = string.Join("-", parts);
        return raw.Length <= MaxSkuLength ? raw : raw[..MaxSkuLength].TrimEnd('-');
    }

    /// <summary>
    /// Asignador incremental anticolisión O(1) por llamada: la primera
    /// ocurrencia de cada combinación queda sin sufijo; los duplicados reciben
    /// correlativo de 2 dígitos (-01, -02…). Se comparte entre ítems del lote
    /// y compara de forma insensible a mayúsculas/minúsculas.
    /// </summary>
    public sealed class BatchAllocator
    {
        private readonly HashSet<string> _used;
        private readonly Dictionary<string, int> _counters = new(StringComparer.OrdinalIgnoreCase);

        public BatchAllocator(IEnumerable<string>? reservedSkus = null)
        {
            _used = new HashSet<string>(
                (reservedSkus ?? Enumerable.Empty<string>())
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select(s => s.Trim()),
                StringComparer.OrdinalIgnoreCase);
        }

        public string Allocate(SkuInput input)
        {
            var baseSku = Build(input);
            if (_used.Add(baseSku))
            {
                _counters[baseSku] = 0;
                return baseSku;
            }

            var suffix = _counters.GetValueOrDefault(baseSku) + 1;
            var candidate = FormatWithSuffix(baseSku, suffix);
            while (!_used.Add(candidate))
            {
                suffix++;
                candidate = FormatWithSuffix(baseSku, suffix);
            }
            _counters[baseSku] = suffix;
            return candidate;
        }

        private static string FormatWithSuffix(string baseSku, int suffix)
        {
            var suffixText = $"-{suffix:00}";
            var maxBaseLen = MaxSkuLength - suffixText.Length;
            var trimmedBase = baseSku.Length <= maxBaseLen ? baseSku : baseSku[..maxBaseLen].TrimEnd('-');
            return $"{trimmedBase}{suffixText}";
        }
    }

    /// <summary>CAT: 3 letras de la primera palabra significativa de la categoría.</summary>
    public static string CategoryCode(string? categoryName)
    {
        var first = Words(categoryName).FirstOrDefault() ?? string.Empty;
        var code = first.Length >= 3 ? first[..3] : first;
        return string.IsNullOrEmpty(code) ? "GEN" : code.PadRight(3, 'X');
    }

    /// <summary>PROD: acrónimo de 4 letras + hash corto de 2 caracteres para evitar colisiones entre productos similares.</summary>
    public static string ProductCode(string? productName)
    {
        var normalized = Normalize(productName);
        if (string.IsNullOrEmpty(normalized)) return "PROD";

        var words = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var acronym = words.Count switch
        {
            0 => "PROD",
            >= 4 => string.Concat(words.Take(4).Select(w => w[0])),
            3 => $"{words[0][0]}{words[1][0]}{words[2][..Math.Min(2, words[2].Length)]}",
            2 => $"{words[0][..Math.Min(2, words[0].Length)]}{words[1][..Math.Min(2, words[1].Length)]}",
            _ => words[0][..Math.Min(4, words[0].Length)].PadRight(4, 'X'),
        };

        return $"{acronym}{ShortHash(normalized)}";
    }

    /// <summary>ESTILO: código distintivo de la prenda + indicador de línea/género (D/C/I/M/U).</summary>
    public static string StyleCode(string? styleName)
    {
        if (string.IsNullOrWhiteSpace(styleName)) return "UNI";

        var lineTag = LineTag(styleName);
        var withoutParens = ParentheticalRegex().Replace(styleName, " ");
        var words = Words(withoutParens);
        if (words.Count == 0) return LineCode(styleName);

        var garment = words.Count switch
        {
            1 => words[0][..Math.Min(4, words[0].Length)],
            2 => $"{words[0][..Math.Min(2, words[0].Length)]}{words[1][..Math.Min(2, words[1].Length)]}",
            _ => string.Concat(words.Take(4).Select(w => w[0])),
        };

        return $"{garment}{lineTag}";
    }

    /// <summary>ESTILO (legacy): línea de la prenda. DAM / CAB / INF / UNI.</summary>
    public static string LineCode(string? styleName)
    {
        var text = Normalize(styleName);
        if (text.Contains("INFANTIL") || text.Contains("NINO") || text.Contains("NINA") || text.Contains("BEBE")) return "INF";
        if (text.Contains("HOMBRE")) return "CAB";
        if (text.Contains("MUJER")) return "DAM";
        return "UNI";
    }

    /// <summary>MAT: 3 letras del material si está definido; vacío si no aplica.</summary>
    public static string MaterialCode(string? materialName)
    {
        var words = Words(materialName);
        if (words.Count == 0) return string.Empty;
        if (words.Count == 1) return words[0][..Math.Min(3, words[0].Length)].PadRight(3, 'X');
        return $"{words[0][..Math.Min(2, words[0].Length)]}{words[1][0]}";
    }

    private static char LineTag(string? styleName)
    {
        var text = Normalize(styleName);
        if (text.Contains("INFANTIL") || text.Contains("NINO") || text.Contains("NINA") || text.Contains("BEBE")) return 'I';
        var hasHombre = text.Contains("HOMBRE");
        var hasMujer = text.Contains("MUJER");
        if (hasHombre && hasMujer) return 'M';
        if (hasHombre) return 'C';
        if (hasMujer) return 'D';
        return 'U';
    }

    private static string ShortHash(string normalizedText)
    {
        const string alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        uint hash = 2166136261u;
        foreach (var ch in normalizedText)
        {
            hash ^= ch;
            hash *= 16777619u;
        }
        var c1 = alphabet[(int)(hash % 36u)];
        var c2 = alphabet[(int)((hash / 36u) % 36u)];
        return $"{c1}{c2}";
    }

    /// <summary>COL: 2 letras de la 1ª palabra + inicial de la 2ª ("Amarillo Estampado" → AMP).</summary>
    public static string ColorCode(string? colorName)
    {
        var words = Words(colorName);
        if (words.Count == 0) return "VAR";
        if (words.Count == 1) return words[0][..Math.Min(3, words[0].Length)].PadRight(3, 'X');
        return $"{words[0][..Math.Min(2, words[0].Length)]}{words[1][0]}";
    }

    /// <summary>TAL: talla directa normalizada, sin guiones ni espacios ("0-3M" → "03M").</summary>
    public static string SizeCode(string? size)
    {
        var code = Normalize(size).Replace(" ", string.Empty);
        return string.IsNullOrEmpty(code) ? "DEF" : code;
    }

    private static List<string> Words(string? value) =>
        Normalize(value)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .ToList();

    /// <summary>Sin tildes, mayúsculas, solo A-Z0-9 y espacios separadores.</summary>
    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;

        var decomposed = value.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (char.IsAsciiLetterOrDigit(c)) sb.Append(char.ToUpperInvariant(c));
            else if (!NonSpacingMarkRegex().IsMatch(c.ToString())) sb.Append(' ');
        }
        return MultipleSpacesRegex().Replace(sb.ToString(), " ").Trim();
    }

    [GeneratedRegex(@"[\p{M}]")]
    private static partial Regex NonSpacingMarkRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultipleSpacesRegex();

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex ParentheticalRegex();
}
