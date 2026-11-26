using Nexo.Application.CasosDeUso.Catalogos.Interfaces;
using Nexo.Application.CasosDeUso.ReglasSoloSicetac.DTOs;
using Nexo.Application.CasosDeUso.ReglasSoloSicetac.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Costeo.Entidades;
using static Nexo.Application.CasosDeUso.ReglasSoloSicetac.clsEvaluadorDeReglas;

namespace Nexo.Application.CasosDeUso.ReglasSoloSicetac;

/// <summary>
/// Crea las reglas que el front ya verificó (origen y destino por código DANE). Es parcial: crea las válidas y reporta las omitidas (duplicadas, código que
/// no existe en el catálogo o tipo de vehículo no válido) con su posición en el envío.
/// </summary>
public sealed record clsCrearReglasSoloSicetacEnLoteCommand(IReadOnlyList<clsReglaEnLoteDto> Reglas) : ICommand<clsLoteReglasResultDto>;

public sealed class clsCrearReglasSoloSicetacEnLoteCommandHandler(
    IReglasSoloSicetacRepository reglas, ITiposVehiculoPort tiposVehiculo, IMunicipiosRepository municipios, IUnitOfWork uow)
    : ICommandHandler<clsCrearReglasSoloSicetacEnLoteCommand, clsLoteReglasResultDto>
{
    public const int MaxReglasPorLote = 1000;

    public async Task<clsLoteReglasResultDto> Handle(clsCrearReglasSoloSicetacEnLoteCommand command, CancellationToken ct = default)
    {
        if (command.Reglas is null || command.Reglas.Count == 0)
            throw new clsValidationFailedException("REGLAS_REQUERIDAS", "Envía al menos una regla.");
        if (command.Reglas.Count > MaxReglasPorLote)
            throw new clsValidationFailedException("DEMASIADAS_REGLAS", $"Un lote admite hasta {MaxReglasPorLote:N0} reglas.");

        var evaluador = new clsEvaluadorDeReglas(
            await clsCatalogoDeReglas.CodigosDaneAsync(municipios, ct),
            new HashSet<string>(await reglas.ClavesOrigenDestinoTipoVehiculoAsync(ct)),
            await clsCatalogoDeReglas.CodigosVehiculoAsync(tiposVehiculo, ct));

        var nuevas = new List<clsReglaSoloSicetac>();
        var omitidas = new List<clsOmitidaDeLoteDto>();
        for (var i = 0; i < command.Reglas.Count; i++)
        {
            var r = command.Reglas[i];
            var (resultado, o, d, v) = evaluador.Evaluar(r?.OrigenDane, r?.DestinoDane, r?.TipoVehiculo);
            switch (resultado)
            {
                case Resultado.Valida: nuevas.Add(new clsReglaSoloSicetac { Origen = o, Destino = d, TipoVehiculo = v }); break;
                case Resultado.Duplicada: omitidas.Add(new(i + 1, $"Ya existe una regla para {o} → {d} ({v}).")); break;
                case Resultado.Incompleta: omitidas.Add(new(i + 1, "El origen, el destino y el tipo de vehículo son obligatorios.")); break;
                case Resultado.OrigenInvalido: omitidas.Add(new(i + 1, $"El origen '{r!.OrigenDane}' no es un código DANE del catálogo de municipios.")); break;
                case Resultado.DestinoInvalido: omitidas.Add(new(i + 1, $"El destino '{r!.DestinoDane}' no es un código DANE del catálogo de municipios.")); break;
                default: omitidas.Add(new(i + 1, $"'{r!.TipoVehiculo}' no es un tipo de vehículo del catálogo.")); break;
            }
        }

        if (nuevas.Count > 0)
        {
            reglas.AgregarRango(nuevas);
            await uow.SaveChangesAsync(ct);
        }
        return new clsLoteReglasResultDto(nuevas.Count, omitidas);
    }
}
