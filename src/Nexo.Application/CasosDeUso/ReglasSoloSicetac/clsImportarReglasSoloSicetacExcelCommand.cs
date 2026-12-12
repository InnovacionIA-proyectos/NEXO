using Nexo.Application.CasosDeUso.Catalogos.Interfaces;
using Nexo.Application.CasosDeUso.ReglasSoloSicetac.DTOs;
using Nexo.Application.CasosDeUso.ReglasSoloSicetac.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common.Abstractions;
using Nexo.Domain.Costeo.Entidades;
using static Nexo.Application.CasosDeUso.ReglasSoloSicetac.clsEvaluadorDeReglas;

namespace Nexo.Application.CasosDeUso.ReglasSoloSicetac;

/// <summary>Carga masiva de reglas "solo SICE-TAC" desde un Excel (.xlsx) ya validado por Api.</summary>
public sealed record clsImportarReglasSoloSicetacExcelCommand(Stream Archivo) : ICommand<clsImportarReglasResultDto>;

public sealed class clsImportarReglasSoloSicetacExcelCommandHandler(
    IExcelReglasSoloSicetacPort excel, IReglasSoloSicetacRepository reglas,
    IVehiculosNexoPort vehiculosNexo, IMunicipiosRepository municipios, IUnitOfWork uow)
    : ICommandHandler<clsImportarReglasSoloSicetacExcelCommand, clsImportarReglasResultDto>
{
    private const int TopeErrores = 20;

    public async Task<clsImportarReglasResultDto> Handle(clsImportarReglasSoloSicetacExcelCommand command, CancellationToken ct = default)
    {
        var filas = excel.Leer(command.Archivo);

        // Claves ya existentes en BD; el HashSet detecta también duplicados DENTRO del archivo.
        var evaluador = new clsEvaluadorDeReglas(
            await clsCatalogoDeReglas.CodigosDaneAsync(municipios, ct),
            new HashSet<string>(await reglas.ClavesOrigenDestinoTipoVehiculoAsync(ct)),
            await clsCatalogoDeReglas.CodigosVehiculoAsync(vehiculosNexo, ct));

        int leidas = 0, creadas = 0, duplicadas = 0, invalidas = 0, fila = 1;
        var nuevas = new List<clsReglaSoloSicetac>();
        var errores = new List<string>();
        void Error(string mensaje) { if (errores.Count < TopeErrores) errores.Add(mensaje); }

        foreach (var f in filas)
        {
            fila++;
            if (string.IsNullOrWhiteSpace(f.Origen) && string.IsNullOrWhiteSpace(f.Destino) && string.IsNullOrWhiteSpace(f.TipoVehiculo))
                continue; // fila vacía: se ignora, no cuenta como leída

            leidas++;
            var (resultado, o, d, v) = evaluador.Evaluar(f.Origen, f.Destino, f.TipoVehiculo);
            switch (resultado)
            {
                case Resultado.Valida:
                    nuevas.Add(new clsReglaSoloSicetac { Origen = o, Destino = d, TipoVehiculo = v });
                    creadas++;
                    break;
                case Resultado.Duplicada:
                    duplicadas++;
                    Error($"Fila {fila}: ya existe una regla para {o} → {d} ({v}).");
                    break;
                case Resultado.Incompleta:
                    invalidas++;
                    Error($"Fila {fila}: origen, destino y tipo de vehículo son obligatorios.");
                    break;
                case Resultado.OrigenInvalido:
                    invalidas++;
                    Error($"Fila {fila}: el origen '{f.Origen}' no es un código DANE del catálogo de municipios.");
                    break;
                case Resultado.DestinoInvalido:
                    invalidas++;
                    Error($"Fila {fila}: el destino '{f.Destino}' no es un código DANE del catálogo de municipios.");
                    break;
                default:
                    invalidas++;
                    Error($"Fila {fila}: '{f.TipoVehiculo}' no es un tipo de vehículo del catálogo.");
                    break;
            }
        }

        if (nuevas.Count > 0)
        {
            reglas.AgregarRango(nuevas);
            await uow.SaveChangesAsync(ct);
        }
        return new clsImportarReglasResultDto(leidas, creadas, duplicadas, invalidas, errores);
    }
}
