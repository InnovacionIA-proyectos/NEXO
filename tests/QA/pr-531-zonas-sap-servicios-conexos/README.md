# Verificación QA — PR #531: zonas SAP de los servicios de región en el API de servicios conexos

Cierra #526 (S9-HU-15.22). Depende de la tabla `tbl_servicios_conexos_zonas` que creó y cargó la PR #528
(ya verificada y mergeada en QA el 30-nov).

## Qué cambia

- **Entidad `clsServicioConexoZona`** y colección `clsServicioConexo.Zonas`, mapeadas en `clsNexoDbContext`
  igual que el esquema de la #528 (PK compuesta `ServicioConexoId`+`Extremo`+`ZonaTarificacion`, índice por
  zona, FK con `OnDelete(Cascade)`).
- `clsServicioConexoDto` devuelve `OrigenZonas`/`DestinoZonas` (vacías si no tiene; ordenadas).
- `clsMunicipiosDelServicio`: `clsCatalogoDeUbicaciones` (municipios + zonas canónicas del catálogo),
  `clsUbicacionDelServicio`, `Validar`/`ValidarEdicion`/`Extremo` — **un extremo lleva un municipio o una
  lista de zonas, nunca los dos** (`MUNICIPIO_Y_ZONAS` si llegan ambos); las zonas se comparan sin distinguir
  mayúsculas pero se guardan en la forma exacta del catálogo (`ZONA_NO_ENCONTRADA` si no existe en
  `tbl_municipios.ZonaTarificacion`); el rechazo por falta de municipio solo aplica si el extremo no trae
  ni municipio ni zonas.
- Crear/lote: guardan las zonas que llegan. Editar: `OrigenZonas`/`DestinoZonas` ausentes no tocan nada;
  una lista (aunque vacía) reemplaza las que había y quita el municipio de ese extremo; un municipio que
  llega quita las zonas que no se mandaron (`AplicarUbicacion`).
- Repositorios: `Include(s => s.Zonas)` en listar/obtener (con `AsSplitQuery()` en el listado paginado) y en
  los `Include` de cotizaciones (`ObtenerConLineasYConexosAsync`, `ObtenerParaMarcarResultadoAsync`,
  `ObtenerParaExportarAsync`) para que el conexo de una cotización traiga sus zonas.
- Índice único (`UQ_servicios_conexos_dimensiones`) y `ExisteDimensionesAsync` **sin cambios**, como pedía la
  issue (ya no hay filas repetidas por municipio desde la #528).

## Verificación hecha

1. **Issue #526 leída completa**: los 6 cambios pedidos (entidad/mapeo, DTO, crear/editar/lote con zonas,
   las 2 validaciones con sus mensajes exactos, cascada al borrar, índice sin cambios) y los 5 criterios de
   aceptación, todos cubiertos uno a uno por el código y los tests.
2. **Código real leído completo**: `clsMunicipiosDelServicio.Extremo` (la pieza central) verificada a mano
   contra los casos límite: municipio+zonas simultáneos, zona que no existe, extremo obligatorio sin ninguno
   de los dos, edición con lista vacía (quita zonas), edición con municipio (quita zonas no enviadas).
   `AplicarUbicacion` en `clsEditarServicioConexoCommand` revisada línea por línea: mantiene el invariante
   "municipio o zonas, nunca los dos" en todas las combinaciones.
3. **Esquema/mapeo comparado contra la PR #528 ya mergeada**: `clsNexoDbContext` mapea exactamente la misma
   tabla (mismas claves, índice y FK) que ya existe y tiene datos reales en QA — no requiere ningún script
   de base nuevo (confirmado también en el comentario de cierre de Ismael en la issue).
4. **Tests nuevos leídos completos** (`clsMunicipiosDelServicioTests`: 13 casos nuevos; `clsServiciosConexosMunicipiosTests`:
   6 casos nuevos de API con la base real): cubren exactamente los casos límite de la issue — crear un
   servicio de región sin municipio, municipio+zonas rechazado, zona inexistente rechazada, lote con filas
   mixtas, editar precio sin tocar zonas, editar reemplaza/vacía/con municipio, borrar en cascada. Los tests
   de API limpian sus propios datos en `Dispose()` (el `ON DELETE CASCADE` de la FK se encarga de las zonas).
5. **Riesgo de conflicto descartado**: `git merge-tree` limpio contra `QA` actual y contra `QA` + PR #530
   juntas (única otra PR abierta en este momento) — sin conflictos entre ambas.
6. **Compilación y pruebas corridas sobre el estado real tras el merge** (`git merge-tree` + `git commit-tree`
   con `QA` + PR #530):
   - `Nexo.Domain.Tests`: **249/249**.
   - `Nexo.Application.Tests`: **1589/1589**.
   - `Nexo.Api.Tests` completa: **1322 superadas**, 24 omitidas, **1 con error** en la primera corrida
     (`clsPriorizacionSagaTests`, módulo de sagas/mensajería que ninguna de las dos PRs toca); confirmado
     como flake al re-correr esa clase sola (8/8 limpias, incluida la que había fallado).

## Resultado

Implementación completa y fiel a los 6 cambios y 5 criterios de aceptación de la issue #526, construida
correctamente sobre la base ya cargada por la #528, sin regresiones.

**Veredicto: apto para mergear a QA.**
