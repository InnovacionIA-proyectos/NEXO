# Verificación QA — PR #513: el retorno de contenedor no se guarda por debajo de su piso SICE-TAC

Cierra #497 (S9-HU-14.6).

## Qué cambia

- `clsPisoDeRetorno.Validar` (nuevo): el retorno de contenedor tiene su propio piso SICE-TAC (el del viaje
  vacío), aparte del piso del flete.
  - Con piso: un retorno menor se rechaza (`400 RETORNO_BAJO_PISO_SICETAC`); al **agregar** una línea que
    retorna contenedor, vacío o 0 también se rechaza; al **editar**, vacío significa «no se toca» (conserva
    el valor guardado).
  - Sin piso verificable, en una línea que retorna contenedor: al **editar** un valor se pide
    `confirmarSinPiso` (`409 PISO_RETORNO_NO_VERIFICABLE`, código propio distinto del del flete); al
    **agregar** se guarda sin pedirla (ese comando no tiene confirmación) — igual que indica la issue #497.
- `clsAgregarLineaCotizacionCommand`/`clsEditarLineaCotizacionCommand`: llaman la validación aparte de la del
  flete, reusando el mismo `ConfirmarSinPiso` del flete (no un flag nuevo) pero con código de error propio.
- `clsLineaCosteoDto`/`clsObtenerCosteoQuery`: exponen `retornaContenedor` en cada línea del costeo.
- `CONTRATO.md` y el contrato de Cotifly actualizados y consistentes con el código (campo nuevo, errores
  nuevos documentados en los dos endpoints).

## Verificación hecha

1. **Código real leído**: `clsPisoDeRetorno.cs` completo — la lógica de "vacío/0 se rechaza solo al agregar
   en una línea que retorna" y "vacío al editar = no se toca" coincide exactamente con los 5 criterios de
   aceptación de la issue #497. Revisé también que `ConfirmarSinPiso` se comparte con la validación del flete
   (simplificación válida: un único flag "guardar sin piso verificado" cubre ambos, solo cambia el código de
   error si se dispara solo por el retorno).
2. **Tests nuevos leídos completos** (`clsPisoDeRetornoTests`, unitarios de la función pura + con los dos
   handlers reales vía mocks): cubren retorno igual/mayor/menor al piso, vacío y 0 al agregar y al editar,
   piso no verificable con y sin confirmación, y que el error del flete sigue ganando cuando ambos pisos
   fallan.
3. **Compilación real** (worktree aparte, Release): sin errores.
4. **Tests reales corridos contra la base real de QA**:
   - `Nexo.Domain.Tests`: 205/205.
   - `Nexo.Application.Tests`: **1440/1440** (coincide con lo que reporta la PR).
   - `Nexo.Api.Tests` completa: **1221 superadas, 22 omitidas, 0 fallidas** — las "74 fallas" que la PR reporta
     en el entorno local del autor (alias, SICE-TAC, vistas analíticas) son de su base local, no de la base
     compartida de QA: contra `dbInformesAutomatizados_Pruebas` no hay ninguna falla.

## Resultado

Regla nueva bien acotada (no toca el piso del flete), con tests exhaustivos y documentación consistente.

**Veredicto: apto para mergear a QA.**
