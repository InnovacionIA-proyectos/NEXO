# Verificación QA — PR #514: columna NombreComercial en las solicitudes

Relacionada con #475 (S9-HU-20.9/#476 depende de esta PR). Se unía después de la #509 y la #511 (ambas ya
mergeadas): el diff real contra `QA` quedó en un solo commit propio (`113a689`).

## Qué cambia

Solo esquema y documentación, sin cambio de comportamiento (el backend aún ignora la columna hasta la
S9-HU-20.9):

- `database/esquema/ESQUEMA_NEXO.sql`: columna `NombreComercial` (`nvarchar(200)`, acepta vacío) en
  `tbl_solicitudes`.
- `database/scripts/S9-HU-20.8_nombre_comercial.sql` (nuevo): Parte A (agrega columna, idempotente) y Parte B
  (llena solicitudes existentes con el nombre de su creador, `LEFT(...,200)` y `NULLIF(LTRIM(RTRIM(...)))`
  para no pisar con vacío) — ambas transaccionales y repetibles. Según la PR, aplicadas en
  `dbTarifario_Nexo_Pruebas.dbo`; en la base del CI solo la Parte A.
- `docs/database/DICCIONARIO-DATOS.md`: documenta la columna y su origen, consistente con el esquema.

## Verificación hecha

1. **Script SQL leído completo**: Parte A idempotente, Parte B transaccional y acotada a filas vacías, trunca
   a 200 y evita pisar con nombres vacíos/espacios.
2. **Columna confirmada en la base real de QA** (`dbInformesAutomatizados_Pruebas.db_NEXO`):
   `COL_LENGTH('db_NEXO.tbl_solicitudes','NombreComercial')` devuelve `400` (bytes, `nvarchar(200)`) — existe,
   verificado de forma independiente.
3. **Compilación real** (worktree aparte, Release): sin errores.
4. **Tests reales corridos contra la base real de QA** (con la columna ya presente):
   - `Nexo.Domain.Tests`: 205/205.
   - `Nexo.Application.Tests`: 1419/1419 (esta rama no incluye los cambios de la #513/retorno, por eso no es
     1440 — correcto, son ramas independientes).
   - `Nexo.Api.Tests` completa: 1221 superadas, 22 omitidas, 0 fallidas — sin regresión por la columna nueva.

## Resultado

Cambio de esquema aditivo y correctamente acotado, documentación consistente.

**Veredicto: apto para mergear a QA.**
