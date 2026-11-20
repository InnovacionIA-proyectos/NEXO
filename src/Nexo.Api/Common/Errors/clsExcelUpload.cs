using Nexo.Application.Common.Exceptions;
using Microsoft.AspNetCore.Http;

namespace Nexo.Api.Common.Errors;

/// <summary>Validación uniforme de archivos subidos (presencia, extensión y contenido); lanza <see cref="clsValidationFailedException"/> para salir con la forma de error estándar.</summary>
public static class clsExcelUpload
{
    private static readonly string[] ExtensionesExcel = { ".xlsx", ".xlsm" };
    private static readonly byte[] FirmaZip = [(byte)'P', (byte)'K'];
    private static readonly byte[] FirmaPdf = [(byte)'%', (byte)'P', (byte)'D', (byte)'F', (byte)'-'];

    /// <summary>Valida el archivo Excel y devuelve un stream de lectura; el llamador lo usa con `await using`.</summary>
    public static Stream AbrirValidado(IFormFile? archivo) => AbrirValidado(archivo, permitirPdf: false);

    /// <summary>Con <paramref name="permitirPdf"/> acepta también un PDF; el tipo real se confirma por los primeros bytes y no solo por la extensión.</summary>
    public static Stream AbrirValidado(IFormFile? archivo, bool permitirPdf)
    {
        if (archivo is null || archivo.Length == 0)
            throw new clsValidationFailedException("ARCHIVO_REQUERIDO", permitirPdf ? "Adjunta un archivo Excel (.xlsx) o PDF." : "Adjunta un archivo Excel (.xlsx).");

        var extension = Path.GetExtension(archivo.FileName).ToLowerInvariant();
        var esPdf = permitirPdf && extension == ".pdf";
        if (!esPdf && !ExtensionesExcel.Contains(extension))
            throw new clsValidationFailedException("FORMATO_NO_SOPORTADO", permitirPdf ? "Solo se aceptan archivos .xlsx, .xlsm o .pdf." : "Solo se aceptan archivos .xlsx o .xlsm.");

        var stream = archivo.OpenReadStream();
        if (!permitirPdf) return stream;

        var inicio = new byte[FirmaPdf.Length];
        var leidos = stream.ReadAtLeast(inicio, inicio.Length, throwOnEndOfStream: false);
        if (stream.CanSeek) stream.Position = 0;
        else stream = new MemoryStream([.. inicio.Take(leidos), .. LeerResto(stream)]);

        var contenidoPdf = leidos >= FirmaPdf.Length && inicio.AsSpan(0, FirmaPdf.Length).SequenceEqual(FirmaPdf);
        var contenidoZip = leidos >= FirmaZip.Length && inicio.AsSpan(0, FirmaZip.Length).SequenceEqual(FirmaZip);
        if (esPdf != contenidoPdf || (!esPdf && !contenidoZip))
        {
            stream.Dispose();
            throw new clsValidationFailedException("FORMATO_NO_SOPORTADO", "El contenido del archivo no corresponde a su extensión (.xlsx, .xlsm o .pdf).");
        }
        return stream;
    }

    private static byte[] LeerResto(Stream stream)
    {
        using var memoria = new MemoryStream();
        stream.CopyTo(memoria);
        stream.Dispose();
        return memoria.ToArray();
    }
}
