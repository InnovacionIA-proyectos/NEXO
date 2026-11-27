# Verificación QA — PR #525: estado Autocosteada, filtro En costeo y vigencia solo en costeo

Cierra #465 (S9-HU-23.3).

## Qué cambia

- **Estado nuevo `Autocosteada`**: `clsEstadoDeSolicitud.Calcular` — con al menos una línea y todas en
  `AutoResuelta` queda Autocosteada (guarda `AutocosteadaAt`); si una Autocosteada deja de cumplirlo vuelve a
  `EnCosteo`; nunca toca Entregada/Descartada. `clsMaquinaEstados` con las transiciones nuevas.
- `clsEstadoDeSolicitudAdapter.RecalcularAsync`: `ExecuteUpdateAsync` condicionado al estado leído (
  `WHERE Estado == estado`), para que dos costeos simultáneos no se pisen. Se invoca tras cada operación que
  cambia líneas (captura, costeo/recosteo en segundo plano, agregar/editar flete, cambiar vehículo, rechazar/
  deshacer rechazo, aplicar propuestas, carga masiva).
- Bandeja: `atencion=encosteo` (solo por estado, sin condiciones sobre líneas); vigencia solo para
  Pendiente/EnCosteo (`clsMaquinaEstados.EstaEnCosteo`), el resto `no_aplica`.
- Tablero: `clsCumplimientoDto` con `autocosteadas`; cumplimiento a tiempo ahora suma Autocosteadas con
  `AutocosteadaAt <= Deadline`.

## Conflicto real encontrado y resuelto

Esta rama se creó antes de que se mergearan las PRs #522 (nombre del comercial y búsqueda en la Bandeja) y
#523 (carrocería). Al calcular el merge real con `git merge-tree` contra `QA` actual apareció **un conflicto
de verdad** (no un espejismo de diff de dos puntas, a diferencia de otros casos de esta sesión): tanto esta PR
como la #522 modifican `clsEfSolicitudesCatalogoRepository.BandejaFilasAsync` — la #522 renombró la variable
local `q` a `consulta` (para no chocar con el nuevo parámetro de búsqueda `q`) y esta PR agrega la condición
`atencion == "encosteo"` sobre la variable vieja `q`.

**Resuelto**: mergeé `QA` dentro de la rama de la PR localmente, resolví el único conflicto real
(uniendo ambos cambios — `atencion is "pendientes" or "encosteo"` sobre la variable ya renombrada `consulta`,
conservando también la búsqueda por texto y `NombreComercial` de la #522) y subí ese merge a la rama real de
la PR (commit `e170043`). Confirmado con `gh pr view --json mergeable,mergeStateStatus`: `MERGEABLE`/`CLEAN`.

## Verificación hecha

1. **Issue #465 leída completa**: las 15 criterios de aceptación revisados contra el código real
   (`clsEstadoDeSolicitud`, `clsMaquinaEstados`, `clsEstadoDeSolicitudAdapter`, `clsObtenerBandejaQuery`,
   `clsMetricasAdapter`).
2. **Código real leído completo**: el recálculo condicional (`WHERE Estado == estado`) evita que dos costeos
   concurrentes se pisen; la máquina de estados tiene exactamente las transiciones de la tabla de la issue;
   la vigencia usa `EstaEnCosteo` (Pendiente/EnCosteo) para decidir `no_aplica`.
3. **Compilación y pruebas corridas sobre la rama ya fusionada con QA** (con el conflicto resuelto, no solo
   en aislamiento):
   - `Nexo.Domain.Tests`: **249/249** (44 nuevas, de la máquina de estados).
   - `Nexo.Application.Tests`: **1550/1550**.
   - `Nexo.Api.Tests` completa: **1307 superadas**, 24 omitidas (igual que siempre), **0 fallidas** —
     incluidas las pruebas de búsqueda por comercial de la #522, confirmando que la resolución del conflicto
     no perdió esa funcionalidad.

## Resultado

Implementación completa de la máquina de estados y sus 15 criterios de aceptación, con un conflicto de merge
real (no espejismo) detectado y resuelto correctamente antes de mergear.

**Veredicto: apto para mergear a QA.**
