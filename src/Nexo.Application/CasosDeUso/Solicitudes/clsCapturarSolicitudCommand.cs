using Nexo.Application.CasosDeUso.Catalogos.Interfaces;
using Nexo.Application.CasosDeUso.DiccionarioCliente.Interfaces;
using System.Globalization;
using System.Text;
using Nexo.Application.CasosDeUso.Solicitudes.DTOs;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes.Validadores;
using Nexo.Application.Common;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Dtos;
using Nexo.Application.Common.Exceptions;
using Nexo.Application.Common.Ports;
using Nexo.Domain.Catalogos.Entidades;
using Nexo.Domain.Costeo.Reglas;
using Nexo.Domain.Cotizaciones.Entidades;
using Nexo.Domain.Enums;
using Nexo.Mensajes.Bandeja;
using Nexo.Domain.Priorizacion.Reglas;
using Nexo.Domain.Solicitudes.Entidades;
using Microsoft.Extensions.DependencyInjection;
using Nexo.Domain.Common;

namespace Nexo.Application.CasosDeUso.Solicitudes;

public sealed record clsCapturaLineaInput(
    string Origen, string Destino, string? TipoVehiculo, string? Carroceria, string? Tipologia,
    string? LineaNegocio, string? ClaseViaje, string? ClaseContenedor, bool? Exclusivo, bool? Consolidado,
    bool? RetornaContenedor, string? CiudadDevolucionContenedor, bool? LevanteContenedorDiferente,
    string? CiudadLevanteContenedor, decimal? ValorAprovisionamiento, decimal? Peso, decimal? ValorMercancia,
    IReadOnlyList<clsPosicionCargaDto>? Posiciones,
    /// <summary>Horas de ESTA línea; null usa el default (1h+1h si la línea ES una devolución de contenedor, si no las de la solicitud).</summary>
    decimal? HorasCargue = null, decimal? HorasDescargue = null,
    /// <summary>Id de tbl_municipios cuando Origen/Destino se escogió del buscador de ciudades; null si viene de texto libre.</summary>
    int? OrigenMunicipioId = null, int? DestinoMunicipioId = null,
    /// <summary>Id de ruta con que Cotifly agrupa las líneas de una misma carga heterogénea; lo pone SIEMPRE Cotifly, nunca NEXO.</summary>
    Guid? GrupoRutaId = null,
    /// <summary>Id de la recomendación del Cubicador usada para capturar esta línea; null si no pasó por el Cubicador.</summary>
    string? IdRecomendacionVehiculo = null,
    /// <summary>Id de tbl_municipios de la ciudad de levante y de la de devolución del contenedor (el de GET /ciudades); null si vienen como texto libre.</summary>
    int? CiudadLevanteMunicipioId = null, int? CiudadDevolucionMunicipioId = null);

public sealed record clsCapturarSolicitudCommand(
    Guid? ClienteId, string? ClienteBp, string Tipo, string? Modalidad, DateTimeOffset? Deadline,
    decimal? ValorEstimado, string? Referencia, decimal? HorasCargue, decimal? HorasDescargue,
    IReadOnlyList<clsCapturaLineaInput> Lineas,
    /// <summary>Notas u observaciones comerciales; distinto de <see cref="Referencia"/> (referencia/PO del cliente).</summary>
    string? Notas = null,
    /// <summary>Nombre del comercial que envía la solicitud (máx. 200). Vacío o solo espacios cuenta como no enviado: se guarda el del usuario autenticado.</summary>
    string? NombreComercial = null) : ICommand<clsCapturaResultDto>;

/// <summary>
/// Captura de necesidades del comercial (licitación o spot): resuelve o crea cliente, ruta y configuración de vehículo desde texto libre y
/// dispara el auto-costeo con la Biblioteca. En cargues masivos (más de 10 líneas) lo difiere a un Task.Run con su propio scope, por lo que
/// el handler depende de IServiceScopeFactory: excepción deliberada a "Application no depende de infraestructura".
/// </summary>
public sealed class clsCapturarSolicitudCommandHandler(
    ISolicitudesRepository solicitudes, IRutasCatalogoPort rutasCatalogo,
    IConfiguracionesVehiculoPort vehiculosCatalogo, IAliasCatalogoPort aliasCatalogo, IVehiculosNexoPort vehiculosNexo,
    IMunicipiosRepository municipiosCatalogo, IClientesPort clientes, IClientesDwPort clientesDw,
    IPropuestaTarifaPort propuestas, IAuditoriaPort auditoria, ICurrentUserPort usuarioActual,
    TimeProvider clock, IPublicadorDeMensajes publicador, IUnitOfWork uow, IServiceScopeFactory scopes, IEstadoDeSolicitudPort estadoDeSolicitud,
    IDiccionarioClienteRepository diccionarioCliente)
    : ICommandHandler<clsCapturarSolicitudCommand, clsCapturaResultDto>
{
    private const int UmbralCosteoDiferido = 10;

    public async Task<clsCapturaResultDto> Handle(clsCapturarSolicitudCommand command, CancellationToken ct = default)
    {
        clsCapturarSolicitudValidador.Validar(command);

        var clienteId = await clsResolucionDeCliente.ResolverAsync(command.ClienteId, command.ClienteBp, clientes, clientesDw, ct);

        var rutas = await rutasCatalogo.ListarAsync(ct);
        var rutasPorClave = clsResolucionDeCatalogos.IndexarRutasPorClave(rutas);

        var vehiculos = await vehiculosCatalogo.ListarAsync(ct);
        var vehiculosPorClave = clsResolucionDeCatalogos.IndexarVehiculosPorClave(vehiculos);
        var oficialidad = await Catalogos.clsOficialidadDeVehiculos.CargarAsync(vehiculosNexo, ct);
        // El diccionario del cliente va antes que los alias generales; ante el mismo texto gana lo que el cliente definió.
        var delCliente = await clsTraduccionDelCliente.CargarAsync(diccionarioCliente, clienteId, ct);
        var aliasVehiculo = delCliente.AliasDeVehiculo(await aliasCatalogo.MapaActivoAsync(clsAliasElemento.TipoVehiculo, ct), oficialidad);
        var aliasContenedor = await aliasCatalogo.MapaActivoAsync(clsAliasElemento.TipoContenedor, ct);
        var carrocerias = await vehiculosNexo.ListarCatalogoDeCarroceriasAsync(ct);

        var municipios = await clsResolucionDeCatalogos.CargarMunicipiosAsync(
            municipiosCatalogo, command.Lineas.Select((l, i) => (i + 1, l.OrigenMunicipioId, l.DestinoMunicipioId)),
            command.Lineas.Select((l, i) => (i + 1, l.CiudadLevanteMunicipioId, l.CiudadDevolucionMunicipioId)), ct);

        var rutasCreadas = 0;
        var vehiculosCreados = 0;

        var solicitud = new clsSolicitud
        {
            ClienteId = clienteId,
            Tipo = Enum.Parse<TipoSolicitud>(command.Tipo, ignoreCase: true),
            Modalidad = ParseModalidad(command.Modalidad),
            Deadline = command.Deadline,
            ValorEstimado = command.ValorEstimado,
            CondicionesServicio = SerializarCondiciones(command),
            Estado = EstadoSolicitud.Pendiente,
            CreadoPor = usuarioActual.Id,
            NombreComercial = clsNombreComercial.Resolver(command.NombreComercial, usuarioActual.Nombre),
        };

        // Default de la solicitud completa para una línea sin horas propias ni devolución de contenedor; el mismo que serializa SerializarCondiciones (4h+4h).
        var horasCargueSolicitud = command.HorasCargue ?? 4m;
        var horasDescargueSolicitud = command.HorasDescargue ?? 4m;

        var numeroLinea = 0;
        foreach (var lr in command.Lineas)
        {
            numeroLinea++;
            var peso = clsCapturarSolicitudValidador.PesoResuelto(lr);

            var (ruta, rutaCreada) = clsResolucionDeCatalogos.ResolverRuta(
                lr.Origen, lr.Destino, rutasPorClave, rutasCatalogo, lr.OrigenMunicipioId, lr.DestinoMunicipioId, municipios);
            if (rutaCreada) rutasCreadas++;

            // La carrocería se guarda en la línea aunque no venga vehículo; en Contenedor es siempre PORTACONTENEDORES, también en la configuración del vehículo si la línea trae uno.
            var claseViajeLinea = ParseClaseViaje(lr.ClaseViaje);
            var carroceriaRecibida = delCliente.CarroceriaDeLinea(lr.Carroceria);
            var carroceriaLinea = clsCarroceriaDeLinea.ParaGuardar(claseViajeLinea, carroceriaRecibida, carrocerias);
            var (vehiculo, vehiculoCreado) = clsResolucionDeCatalogos.ResolverVehiculo(
                lr.TipoVehiculo, clsCarroceriaDeLinea.EsContenedor(claseViajeLinea) ? clsCarroceriaDeLinea.Portacontenedores : carroceriaRecibida,
                vehiculosPorClave, vehiculosCatalogo, aliasVehiculo, oficialidad);
            if (vehiculoCreado) vehiculosCreados++;

            var ciudades = clsCiudadesDeContenedor.Resolver(
                numeroLinea, lr.Origen, lr.OrigenMunicipioId, lr.CiudadLevanteContenedor, lr.CiudadLevanteMunicipioId,
                lr.CiudadDevolucionContenedor, lr.CiudadDevolucionMunicipioId, lr.RetornaContenedor, lr.LevanteContenedorDiferente, municipios);
            // Solo una línea que ES una devolución de contenedor arranca con 1h+1h; el tramo vacío de un "retorna contenedor" se calcula
            // aparte (clsPropuestaTarifaAdapter).
            var lineaNegocio = clsLineasDeNegocio.Reconocer(lr.LineaNegocio);
            if (lineaNegocio is null && !string.IsNullOrWhiteSpace(lr.LineaNegocio))
                throw new clsValidationFailedException("LINEA_NEGOCIO_INVALIDO",
                    $"Línea {numeroLinea}: la línea de negocio «{lr.LineaNegocio.Trim()}» no es válida. Usa: {clsLineasDeNegocio.NombresSeparados}.");
            var (horasCargue, horasDescargue) = clsResolucionHorasLinea.Resolver(
                lr.HorasCargue, lr.HorasDescargue, lineaNegocio == LineaNegocio.DevolucionContenedor,
                horasCargueSolicitud, horasDescargueSolicitud);

            solicitud.Lineas.Add(new clsLineaSolicitud
            {
                SolicitudId = solicitud.Id,
                RutaId = ruta.Id,
                clsRuta = ruta,
                ConfigVehiculoId = vehiculo?.Id,
                clsConfiguracionVehiculo = vehiculo,
                Carroceria = carroceriaLinea,
                Tipologia = ParseTipologia(lr.Tipologia),
                LineaNegocio = lineaNegocio,
                ClaseViaje = claseViajeLinea,
                ClaseContenedor = clsResolucionDeCatalogos.ResolverClaseContenedor(lr.ClaseContenedor, aliasContenedor),
                Exclusivo = lr.Exclusivo ?? false,
                Consolidado = lr.Consolidado ?? false,
                RetornaContenedor = ciudades.RetornaContenedor,
                CiudadDevolucionContenedor = ciudades.CiudadDevolucion,
                CiudadDevolucionMunicipioId = ciudades.CiudadDevolucionMunicipioId,
                LevanteContenedorDiferente = ciudades.LevanteDiferente,
                CiudadLevanteContenedor = ciudades.CiudadLevante,
                CiudadLevanteMunicipioId = ciudades.CiudadLevanteMunicipioId,
                ValorAprovisionamiento = ciudades.CiudadLevante is not null ? lr.ValorAprovisionamiento : null,
                HorasCargue = horasCargue,
                HorasDescargue = horasDescargue,
                Peso = peso,
                ValorMercancia = lr.ValorMercancia,
                Dimensiones = lr.Posiciones is { Count: > 0 }
                    ? System.Text.Json.JsonSerializer.Serialize(lr.Posiciones, clsPosicionCargaDto.Json)
                    : null,
                GrupoRutaId = lr.GrupoRutaId,
                NumeroLinea = numeroLinea,
                IdRecomendacionVehiculo = lr.IdRecomendacionVehiculo,
            });
        }

        var parametros = await solicitudes.ParametrosScoreAsync(ct);
        solicitud.ScorePrioridad = (decimal)clsScorePrioridadCalculator.Calcular(solicitud, parametros, clock.GetUtcNow()).Total;

        solicitudes.Agregar(solicitud);
        auditoria.Registrar(usuarioActual.Id, "solicitudes", solicitud.Id, "captura",
            $"{{\"tipo\":\"{solicitud.Tipo}\",\"lineas\":{solicitud.Lineas.Count},\"rutasCreadas\":{rutasCreadas},\"vehiculosCreados\":{vehiculosCreados}}}");

        // La bandeja tiene una fila más. Se avisa UNA vez por captura, no una por línea:
        // lo que cambia es que entró la solicitud, no cuántas líneas trae.
        await publicador.PublicarAsync(
            new clsBandejaCambio(clsMotivoDeCambio.SolicitudNueva, clock.GetUtcNow()), ct);

        await uow.SaveChangesAsync(ct);

        if (solicitud.Lineas.Count > UmbralCosteoDiferido)
        {
            LanzarAutoCosteoEnSegundoPlano(solicitud.Id, usuarioActual.Id);
            return new clsCapturaResultDto(
                solicitud.Id, solicitud.Lineas.Count, rutasCreadas, vehiculosCreados, solicitud.ScorePrioridad,
                0, solicitud.Lineas.Count, CosteoEnProceso: true);
        }

        var (fletes, porCostear) = await AutoCostearAsync(solicitudes, propuestas, auditoria, uow, solicitud, usuarioActual.Id, ct);
        // Con todas las líneas autocosteadas la solicitud queda Autocosteada.
        await estadoDeSolicitud.RecalcularAsync(solicitud.Id, ct);
        return new clsCapturaResultDto(
            solicitud.Id, solicitud.Lineas.Count, rutasCreadas, vehiculosCreados, solicitud.ScorePrioridad,
            fletes, porCostear, CosteoEnProceso: false);
    }

    /// <summary>
    /// Auto-costeo al capturar: precarga como flete el VALOR MÁS ALTO propuesto por la Biblioteca. Best-effort: si no responde, la captura no
    /// falla y todo queda por costear. Estático y con solo sus dependencias para resolverlas desde un scope PROPIO (las de la petición ya terminada
    /// lanzarían ObjectDisposedException).
    /// </summary>
    private static async Task<(int Fletes, int PorCostear)> AutoCostearAsync(
        ISolicitudesRepository solicitudesRepo, IPropuestaTarifaPort propuestasPort, IAuditoriaPort auditoriaPort,
        IUnitOfWork unitOfWork, clsSolicitud solicitud, Guid usuarioId, CancellationToken ct)
    {
        try
        {
            var propuesta = await propuestasPort.ProponerAsync(solicitud.Id, ct);
            var cotizacion = new clsCotizacion { SolicitudId = solicitud.Id, Estado = EstadoCotizacion.Borrador, EsAutoCosteo = true };
            var fletes = 0;

            foreach (var linea in solicitud.Lineas)
            {
                var p = propuesta.Lineas.FirstOrDefault(x => x.LineaId == linea.Id);

                // El flete se guarda solo con valor propuesto y sin motivo de pendiente, sea cual sea el camino de decisión; el aprovisionamiento y
                // el retorno del contenedor salen de la propuesta (tramos vacíos de SICE-TAC), no de lo que mande el cliente.
                if (p is { Autocosteable: true, ValorPropuesto: { } valor })
                {
                    cotizacion.Lineas.Add(new clsCotizacionLinea
                    {
                        CotizacionId = cotizacion.Id,
                        LineaSolicitudId = linea.Id,
                        ValorFlete = valor,
                        ValorAprovisionamiento = p.AprovisionamientoContenedor?.Valor,
                        ValorRetornoContenedor = p.RetornoContenedor?.Valor,
                        Fuente = p.FuentePropuesta switch
                        {
                            "sicetac" => FuenteFlete.Sicetac,
                            "plaza" => FuenteFlete.Tarifario,
                            "historico_sap" => FuenteFlete.Historica,
                            _ => FuenteFlete.Manual,
                        },
                    });
                    linea.ValorAprovisionamiento = p.AprovisionamientoContenedor?.Valor;
                    linea.EstadoLinea = EstadoLinea.AutoResuelta;
                    linea.MotivoPendiente = null;
                    fletes++;
                }
                else if (p is not null)
                {
                    // Pendiente: sin ningún valor propuesto, o con un motivo que impide guardarlo solo (línea de Cupo sin
                    // vehículo, SICE-TAC no vigente, tramo vacío sin piso). Si hay un valor recomendado se deja a la vista.
                    linea.EstadoLinea = EstadoLinea.PorCostear;
                    if (linea.LevanteContenedorDiferente) linea.ValorAprovisionamiento = p.AprovisionamientoContenedor?.Valor;
                    linea.MotivoPendiente = p.MotivoPendiente ?? (p.ValorPropuesto is { } recomendado
                        ? $"El Administrador de Tarifas debe validar la tarifa (recomendado: {clsMoneda.Pesos(recomendado)} - {p.FuentePropuesta})."
                        : "Ninguna fuente trae un valor para la línea: el Administrador de Tarifas debe ingresar la tarifa.");
                }
                else
                {
                    // Toda línea de la solicitud tiene su propuesta; esta rama es una red de seguridad.
                    linea.EstadoLinea = EstadoLinea.PorCostear;
                    linea.MotivoPendiente = "No se pudo consultar la Biblioteca para esta línea.";
                }
            }

            if (fletes > 0)
            {
                cotizacion.Total = cotizacion.Lineas.Sum(l => l.ValorFlete + (l.ValorAprovisionamiento ?? 0) + (l.ValorRetornoContenedor ?? 0));
                solicitudesRepo.AgregarCotizacion(cotizacion);
                auditoriaPort.Registrar(usuarioId, "cotizaciones", cotizacion.Id, "auto_costeo",
                    $"{{\"fletes\":{fletes},\"total\":{cotizacion.Total}}}");
            }
            await unitOfWork.SaveChangesAsync(ct);
            return (fletes, solicitud.Lineas.Count - fletes);
        }
        catch (Exception ex)
        {
            // Red de seguridad: solo se llega si ProponerAsync falla antes de devolver nada (una fuente caída en una línea la aísla él mismo);
            // se deja un motivo explícito en vez de un PorCostear mudo.
            foreach (var linea in solicitud.Lineas)
                linea.MotivoPendiente = $"No se pudo consultar la Biblioteca: {ex.Message}";
            return (0, solicitud.Lineas.Count);
        }
    }

    /// <summary>Cargues masivos: el auto-costeo tomaría minutos, así que corre en segundo plano con su PROPIO scope de DI (el de la petición ya terminó). Fire-and-forget deliberado.</summary>
    private void LanzarAutoCosteoEnSegundoPlano(Guid solicitudId, Guid usuarioId)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = scopes.CreateScope();
                var repo = scope.ServiceProvider.GetRequiredService<ISolicitudesRepository>();
                var props = scope.ServiceProvider.GetRequiredService<IPropuestaTarifaPort>();
                var audit = scope.ServiceProvider.GetRequiredService<IAuditoriaPort>();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var estado = scope.ServiceProvider.GetRequiredService<IEstadoDeSolicitudPort>();

                var solicitud = await repo.ObtenerConLineasAsync(solicitudId, CancellationToken.None);
                if (solicitud is null) return;

                await AutoCostearAsync(repo, props, audit, unitOfWork, solicitud, usuarioId, CancellationToken.None);
                await estado.RecalcularAsync(solicitudId, CancellationToken.None);
            }
            catch (Exception)
            {
                // Best-effort en segundo plano: sin logger inyectable aquí (Application no
                // depende de Microsoft.Extensions.Logging por ahora); las líneas quedan
                // PorCostear y se atienden manualmente si esto falla.
            }
        });
    }



    private static string SerializarCondiciones(clsCapturarSolicitudCommand command)
    {
        var condiciones = new clsCondicionesServicioDto(
            string.IsNullOrWhiteSpace(command.Referencia) ? null : command.Referencia.Trim(),
            new clsTiemposLogisticosDto(command.HorasCargue ?? 4m, command.HorasDescargue ?? 4m),
            Notas: string.IsNullOrWhiteSpace(command.Notas) ? null : command.Notas.Trim());
        return System.Text.Json.JsonSerializer.Serialize(condiciones, clsCondicionesServicioDto.Json);
    }

    // El validador ya garantizó que parsea; aquí solo se convierte.
    private static ModalidadSolicitud? ParseModalidad(string? valor) =>
        string.IsNullOrWhiteSpace(valor) ? null : Enum.Parse<ModalidadSolicitud>(valor, ignoreCase: true);

    private static TipologiaCarga? ParseTipologia(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor)) return null;
        var normalizado = clsResolucionDeCatalogos.SinTildes(valor).Replace(" ", "").Replace("/", "").Replace("-", "").Replace("_", "");
        foreach (var t in Enum.GetValues<TipologiaCarga>())
            if (normalizado.Contains(t.ToString(), StringComparison.OrdinalIgnoreCase))
                return t;
        return null;
    }

    private static ClaseViaje? ParseClaseViaje(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor)) return null;
        var n = clsResolucionDeCatalogos.SinTildes(valor).Replace(" ", "").Replace("/", "").Replace("-", "").Replace("_", "").ToUpperInvariant();
        if (n.Contains("EXTRADIMENSION")) return ClaseViaje.Extradimensionado;
        if (n.Contains("CONTENEDOR")) return ClaseViaje.Contenedor;
        if (n.Contains("CUPO")) return ClaseViaje.Cupo;
        if (n.Contains("SUELTA")) return ClaseViaje.CargaSuelta;
        return null;
    }
}
