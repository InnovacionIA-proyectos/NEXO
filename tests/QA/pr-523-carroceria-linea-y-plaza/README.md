# Verificación QA — PR #523: carrocería de la línea y de las tarifas de plaza

Cierra #491 (S9-HU-19.9). Depende de las columnas del PR #518 (ya mergeado).

## Qué cambia

**La línea (ítem 18):**
- `clsCarroceriaDeLinea`: la carrocería se guarda en la línea aunque no tenga vehículo; en Contenedor siempre
  `PORTACONTENEDORES` (venga lo que venga). Al leer, es la de la línea y, si está vacía, la de su
  configuración de vehículo.
- Aplica en captura, carga por lotes (`resolver-catalogos`/`lineas:bulk`), `clsCrearSolicitudCommand`, costeo
  y propuesta/piso SICE-TAC.
- Cambiar el vehículo deja la carrocería de la línea igual a la del vehículo elegido; si este no trae,
  conserva la suya; en Contenedor siempre Portacontenedores.

**Tarifas de plaza (ítem 9):**
- `Carroceria` opcional en crear/editar, validada contra el catálogo, guardada en mayúsculas; en Contenedor
  solo Portacontenedores o vacío (`400 CARROCERIA_INVALIDA`).
- La regla de duplicadas pasa a 8 campos (API, importación y `ExisteAsync`).
- Importación/exportación de Excel con la columna `CARROCERIA`.
- **Matching de costeo** (`clsTarifaPlazaInternaAdapter.NivelDeMatching`/`ElegirMejor`): la carrocería es un
  filtro ESTRICTO que no se relaja en el nivel tolerante (una tarifa de estacas nunca sirve a una línea de
  furgón); una tarifa sin carrocería aplica a cualquiera; una línea sin carrocería solo toma tarifas sin
  carrocería; si aplican una con la carrocería de la línea y otra sin ella, gana la de la carrocería **aunque
  valga menos**.

## Problemas encontrados y corregidos

Al correr la suite completa contra el **estado real tras el merge** (construido con `git merge-tree` +
`git commit-tree`, no solo la rama aislada — la PR usa columnas y tests de PRs ya mergeadas), **2 pruebas
fallaron**:

1. **`clsImportarTarifasPlazaExcelTests.El_export_trae_las_columnas_de_departamento...`** (prueba existente,
   no tocada por esta PR): esperaba la lista de encabezados SIN `CARROCERIA`, pero el export ahora la incluye
   (entre `TIPO VEHICULO` y `VALOR`, confirmado real). Corregido: se agregó `CARROCERIA` a la lista esperada
   (el índice de columna que la prueba usa para filtrar filas, `TIPO VEHICULO` en la posición 7, no se movió).
2. **`clsCarroceriaApiTests.Una_linea_con_vehiculo_y_carroceria_la_guarda_en_la_linea_y_en_el_vehiculo`**
   (prueba nueva de esta PR): esperaba que la configuración de vehículo quedara con `"Estacas"` (tal como se
   envió), pero quedó con `"ESTACAS"`. Verificado directamente contra la base real de QA: ya existe una
   configuración `3S3`+`Estacas` creada el **2026-10-06** (mucho antes de esta PR), guardada en mayúsculas —
   `ResolverVehiculo` la reutiliza por clave normalizada en vez de crear una nueva con la mayúscula/minúscula
   exacta del texto recibido. Es un detalle incidental de datos preexistentes en la base compartida, no un
   defecto de la lógica nueva de esta PR. Corregido: la aserción compara sin distinguir mayúsculas/minúsculas
   (lo que de verdad importa es que la carrocería sí quedó registrada, no su forma exacta).

Ambos arreglos subidos a la rama real de la PR (commit `dd9b2ac`).

## Verificación hecha

1. **Issue #491 leída completa**: los 12 criterios de aceptación revisados contra el código real
   (`clsCarroceriaDeLinea`, `clsCambiarVehiculoLineaCommand`, `clsResolucionDeTarifaPlaza.ResolverCarroceria`,
   `NivelDeMatching`/`ElegirMejor`).
2. **Tests nuevos leídos completos** (`clsCarroceriaEnPlazaMatchingTests`, `clsCarroceriaApiTests`,
   `clsCarroceriaDeLineaTests`): cubren exactamente los casos críticos (estricto en el nivel tolerante, gana
   la de carrocería aunque valga menos, sin carrocería aplica a cualquiera).
3. **Riesgo de conflicto en `clsTarifaPlazaInternaAdapter.cs` investigado a fondo**: el diff de 2 puntas
   parecía reintroducir la búsqueda de municipio por "contiene" que la PR #517 había eliminado (`nunca por
   contención`). Verificado con `git merge-tree` que el merge real a 3 vías conserva el fix de #517 intacto —
   era otro espejismo del diff, no una regresión.
4. **Compilación y pruebas corridas sobre el estado real tras el merge** (construido con `merge-tree` +
   `commit-tree`, no solo la rama aislada):
   - `Nexo.Domain.Tests`: 205/205.
   - `Nexo.Application.Tests`: 1547/1547.
   - `Nexo.Api.Tests` completa: **1288 superadas**, 24 omitidas (igual que siempre), **0 fallidas** —
     confirmado después de aplicar los 2 fixes de pruebas.

## Resultado

Lógica de costeo correcta y fiel a los 12 criterios de aceptación de la issue #491, con dos pruebas corregidas
(una por un cambio real y documentado del export, otra por un detalle de datos preexistentes en la base
compartida, no un defecto de la PR).

**Veredicto: apto para mergear a QA** (con el fix de pruebas incluido).
