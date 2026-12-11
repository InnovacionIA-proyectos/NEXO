using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Common;

namespace Nexo.Application.CasosDeUso.MapeoExcel.Desglose;

/// <summary>
/// Las claves y los valores que se guardan de un desglose confirmado (las claves de la ventana de desglose del front). Todo se guarda como texto, con las claves en orden
/// alfabético: comparar el JSON sirve para saber si cambió. Los textos no se validan contra los catálogos: se guarda lo que manda el front, que ya viene de sus listas.
/// </summary>
public static class clsValoresDeDesglose
{
    public const int MaxTextoValor = 150;
    public const decimal PesoMaximoKg = 100_000m;

    private enum Tipo { Texto, SiNo, Peso, Valor }

    private static readonly Dictionary<string, Tipo> Claves = new(StringComparer.OrdinalIgnoreCase)
    {
        ["lineaNegocio"] = Tipo.Texto, ["claseViaje"] = Tipo.Texto, ["claseContenedor"] = Tipo.Texto, ["tipoVehiculo"] = Tipo.Texto,
        ["carroceria"] = Tipo.Texto, ["ciudadDevolucion"] = Tipo.Texto,
        ["exclusivo"] = Tipo.SiNo, ["consolidado"] = Tipo.SiNo, ["retornaContenedorSiNo"] = Tipo.SiNo, ["levanteContenedorDiferente"] = Tipo.SiNo,
        ["peso"] = Tipo.Peso, ["valorMercancia"] = Tipo.Valor,
    };

    public static IReadOnlyCollection<string> ClavesValidas => Claves.Keys;

    private static readonly Regex Numero = new(@"^\d+(?:[.,]\d+)?$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public const string Si = "Sí";
    public const string No = "No";

    /// <summary>
    /// Valida los valores de un texto y los deja como texto con la escritura canónica de cada clave; los null o vacíos no se guardan (ese campo no aplica).
    /// <c>CAMPO_DESGLOSE_INVALIDO</c> para una clave que no está en la tabla; <c>VALOR_DESGLOSE_INVALIDO</c> (con el texto y la clave) para un valor que no cumple o que llega como objeto o lista.
    /// </summary>
    public static SortedDictionary<string, string> Validar(string texto, IReadOnlyDictionary<string, JsonElement>? valores)
    {
        var resultado = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (clave, valor) in valores ?? new Dictionary<string, JsonElement>())
        {
            var canonica = Claves.Keys.FirstOrDefault(k => k.Equals(clave?.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new clsValidationFailedException("CAMPO_DESGLOSE_INVALIDO",
                    $"«{clave}» no es una clave del desglose. Claves válidas: {string.Join(", ", Claves.Keys)}.");

            var guardado = Convertir(texto, canonica, Claves[canonica], valor);
            if (guardado is null) resultado.Remove(canonica);
            else resultado[canonica] = guardado;
        }
        return resultado;
    }

    private static clsValidationFailedException Invalido(string texto, string clave, string motivo) =>
        new("VALOR_DESGLOSE_INVALIDO", $"El valor de «{clave}» para «{texto}» no es válido: {motivo}.");

    private static string? Convertir(string texto, string clave, Tipo tipo, JsonElement valor)
    {
        switch (valor.ValueKind)
        {
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return null;
            case JsonValueKind.Object:
            case JsonValueKind.Array:
                throw Invalido(texto, clave, "llegó un objeto o una lista, y solo se acepta texto, número o sí/no");
        }

        // true/false se convierte a «Sí»/«No» antes de validar, en cualquier clave.
        string crudo;
        if (valor.ValueKind is JsonValueKind.True or JsonValueKind.False)
            crudo = valor.ValueKind == JsonValueKind.True ? Si : No;
        else if (valor.ValueKind == JsonValueKind.Number)
            crudo = valor.GetRawText();
        else
            crudo = valor.GetString() ?? string.Empty;

        var limpio = crudo.Trim();
        if (limpio.Length == 0) return null;

        switch (tipo)
        {
            case Tipo.Texto:
                var t = clsTexto.Limpiar(limpio)!;
                if (t.Length > MaxTextoValor) throw Invalido(texto, clave, $"admite máximo {MaxTextoValor} caracteres");
                return t;

            case Tipo.SiNo:
                return clsTexto.Normalizar(limpio) switch
                {
                    "SI" or "S" or "TRUE" => Si,
                    "NO" or "N" or "FALSE" => No,
                    _ => throw Invalido(texto, clave, "usa «Sí» o «No»"),
                };

            default:
                var numero = LeerNumero(limpio) ?? throw Invalido(texto, clave, "es un número sin signo ni separador de miles (el punto o la coma es el decimal)");
                numero = Math.Round(numero, 2);
                if (tipo == Tipo.Peso && (numero <= 0 || numero > PesoMaximoKg))
                    throw Invalido(texto, clave, $"el peso va en kg, mayor que 0 y hasta {PesoMaximoKg:N0}");
                if (tipo == Tipo.Valor && numero < 0)
                    throw Invalido(texto, clave, "no puede ser negativo");
                return Formato(numero);
        }
    }

    /// <summary>
    /// El número como se escribe: dígitos con un punto o una coma que es SIEMPRE el decimal («1.500» y «1,500» son 1,5; «1.500.000» no vale). Null si no cumple.
    /// </summary>
    public static decimal? LeerNumero(string texto)
    {
        if (!Numero.IsMatch(texto)) return null;
        return decimal.TryParse(texto.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    /// <summary>El número con punto y sin ceros de más: 4500,50 → «4500.5»; 4500.0 → «4500».</summary>
    public static string Formato(decimal numero) => numero.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>El JSON de los valores, con las claves en orden alfabético y las tildes tal cual.</summary>
    public static string ASerializado(IReadOnlyDictionary<string, string> valores) =>
        JsonSerializer.Serialize(valores.OrderBy(v => v.Key, StringComparer.Ordinal).ToDictionary(v => v.Key, v => v.Value), Json);

    public static IReadOnlyDictionary<string, string> Leer(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new Dictionary<string, string>();
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? []; }
        catch (JsonException) { return new Dictionary<string, string>(); }
    }

    public static bool? ASiNo(string? valor) => valor switch { Si => true, No => false, _ => null };
}
