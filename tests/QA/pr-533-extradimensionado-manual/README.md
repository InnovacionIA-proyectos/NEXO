# Verificación QA — PR #533: el Extradimensionado nunca se costea solo

Cierra #532 (S9-HU-29.7). Sale de la matriz de permisos por línea de negocio validada por Jhon Fredy
(3-dic-2026): toda carga extradimensionada, en las tres líneas de negocio, siempre la costea a mano el
Administrador de Tarifas (lleva permisos, escoltas y vehículos especiales).

## Qué cambia

- `clsReglaDeCosteo.EsSiempreManual(claseViaje)`: `true` solo para `ClaseViaje.Extradimensionado`.
  `MotivoExtradimensionado`: "Extradimensionado: la tarifa la pone el Administrador de Tarifas."
- `clsPropuestaTarifaAdapter` (único punto por el que pasan la propuesta por solicitud y la de una línea):
  si la línea es Extradimensionado, el `MotivoPendiente` de la propuesta se reemplaza por ese motivo fijo,
  **sin tocar** el valor recomendado ni el piso SICE-TAC (se siguen calculando y se muestran como
  referencia en la propuesta).
- Como `clsPropuestaLineaDto.Autocosteable` exige `MotivoPendiente == null` (`PropuestaTarifaDtos.cs:42`),
  la línea queda `PorCostear` en los 4 caminos que usan esa propiedad: capturar, costear, recostear y
  «Aplicar todas las propuestas» (`clsCapturarSolicitudCommand.cs`). Una solicitud con solo líneas de
  Extradimensionado no pasa a `Autocosteada`. Mismo mecanismo que ya usa Cupo sin vehículo.
- Aplica en las tres líneas de negocio y en las tres entradas (Nueva solicitud, Excel, Cotifly), porque el
  punto de cambio es único (`clsPropuestaTarifaAdapter`). Las líneas ya guardadas no se tocan (ninguna de
  las 42 de Extradimensionado ya autocosteadas en la base de pruebas se modifica — confirmado que la PR no
  toca ningún script de datos).

## Verificación hecha

1. **Issue #532 leída completa**: los 4 criterios de aceptación (línea con tarifa en la Biblioteca queda
   Por costear con motivo y valor recomendado a la vista; solicitud solo con Extradimensionado no pasa a
   Autocosteada; costear/recostear/aplicar-propuestas no la dejan AutoResuelta; las demás clases de viaje
   se costean igual) cubiertos uno a uno por el código y los tests.
2. **Mecanismo verificado línea por línea**: confirmado que `Autocosteable` (la propiedad que de verdad usa
   `clsCapturarSolicitudCommand.AutoCostearAsync` para decidir `AutoResuelta` vs `PorCostear`) está en
   `clsPropuestaLineaDto` (`PropuestaTarifaDtos.cs:42`), no en `clsDecisionDeFlujo`, y que el adaptador
   construye el DTO con el `motivoPendiente` ya sobreescrito — el override sí llega al punto real de
   decisión, no se queda en un objeto intermedio.
3. **Valor recomendado y piso SICE-TAC confirmados como no tocados**: en `clsPropuestaTarifaAdapter`, `valor`,
   `sicetac`, `plaza` e `historico` se calculan exactamente igual que antes; solo `motivoPendiente` cambia
   para Extradimensionado.
4. **Tests de dominio leídos completos** (`clsExtradimensionadoManualDominioTests`): `EsSiempreManual` probado
   con las 4 clases de viaje y `null` (solo Extradimensionado da `true`); una decisión con el motivo de
   Extradimensionado no es `Autocosteable` aunque traiga valor.
5. **Tests de API leídos completos** (`clsExtradimensionadoManualTests`, con la base real): una línea
   Extradimensionado con tarifa vigente en la Biblioteca sale con valor pero no autocosteable (vs. una línea
   de control sin clase de viaje, que sí); capturar una solicitud con solo líneas de Extradimensionado la
   deja `Pendiente` con ambas líneas `PorCostear` y el motivo exacto. Los tests limpian sus propios datos
   en `Dispose()` (tarifa de plaza, cotizaciones, líneas, solicitud y rutas de prueba).
6. **Riesgo de conflicto descartado**: el diff de dos puntas contra `QA` actual mostraba también los
   cambios de las PRs #530 y #531 (ya mergeadas) — espejismo porque la rama de esta PR es anterior a esas
   dos. Confirmado con `git merge-tree`: merge limpio, sin conflictos; los únicos archivos propios de esta
   PR son los 2 de código (`clsReglaDeCosteo.cs`, `clsPropuestaTarifaAdapter.cs`), 2 de tests, `CONTRATO.md`
   y el doc de integración con Cotifly.
7. **Compilación y pruebas corridas sobre el estado real tras el merge** (`git merge-tree` +
   `git commit-tree` contra `QA` actual):
   - `Nexo.Domain.Tests`: **255/255** (6 nuevas).
   - `Nexo.Application.Tests`: **1589/1589**.
   - `Nexo.Api.Tests` completa: **1325 superadas**, 24 omitidas, **0 fallidas** (limpia en la primera
     corrida, sin flakes esta vez).

## Resultado

Cambio quirúrgico en un único punto (`clsPropuestaTarifaAdapter`), fiel a los 4 criterios de aceptación de
la issue #532, sin tocar base ni afectar las demás clases de viaje.

**Veredicto: apto para mergear a QA.**
