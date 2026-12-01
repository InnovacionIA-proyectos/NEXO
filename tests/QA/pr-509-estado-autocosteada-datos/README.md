# Verificación QA — PR #509: estado Autocosteada — columna AutocosteadaAt y script de datos

Relacionada con #466 (la S9-HU-23.3/#465 depende de esta PR).

## Qué cambia

Solo esquema de base de datos y documentación, sin cambio de comportamiento de la aplicación:

- `database/esquema/ESQUEMA_NEXO.sql`: columna `AutocosteadaAt` (`datetimeoffset`, acepta vacío) en
  `tbl_solicitudes`, y el comentario de `Estado` con el valor nuevo `Autocosteada`.
- `database/scripts/S9-HU-23.6_estado_autocosteada.sql` (nuevo), en dos partes:
  - **Parte A** (agrega la columna, idempotente) — según la propia PR, ya aplicada el 26-nov-2026 tanto en
    `dbTarifario_Nexo_Pruebas.dbo` como en `dbInformesAutomatizados_Pruebas.db_NEXO` (la base real de QA que
    usa el CI).
  - **Parte B** (pasa solicitudes existentes a `Autocosteada`) — apagada a propósito (`@EjecutarParteB = 0`)
    hasta que se despliegue la S9-HU-23.3; solo corre la vista previa. Correcto: el backend actual no conoce
    el valor `Autocosteada`, así que activarla ahora rompería la Bandeja/Mesa/Tablero.
- `docs/database/DICCIONARIO-DATOS.md`: documenta la columna y el estado nuevo, consistente con el esquema.

## Verificación hecha

1. **Código del script leído completo**: Parte A idempotente (`COL_LENGTH` antes de `ALTER TABLE`), Parte B
   transaccional, con filtro de carrera (`WHERE s.Estado IN (...)` repetido en el `UPDATE`) y criterio exacto
   de la issue (todas las líneas en `AutoResuelta`). El commit de ajuste (`b0ee63b`) solo corrige que los
   `PRINT`/`CONCAT` usen literales `N''` (Unicode) y documenta que la Parte A ya corrió también en la base
   del CI.
2. **Columna confirmada en la base real de QA** (`dbInformesAutomatizados_Pruebas`, esquema `db_NEXO`):
   `COL_LENGTH('db_NEXO.tbl_solicitudes','AutocosteadaAt')` devuelve `10` (existe) contra las 16.825 filas
   actuales de `tbl_solicitudes` — consistente con lo que afirma la PR, verificado de forma independiente.
3. **Compilación real** (worktree aparte, `dotnet build Nexo.Clean.sln -c Release`): sin errores — la columna
   nueva no rompe el mapeo de EF Core (la entidad no la expone todavía, como corresponde: la mapea la S9-HU-23.3).
4. **Tests reales corridos contra la base real de QA** (con la columna ya presente):
   - `Nexo.Domain.Tests`: 205/205.
   - `Nexo.Application.Tests`: 1419/1419.
   - `Nexo.Api.Tests` completa: 1221 superadas, 22 omitidas (servicios externos, igual que antes), 0 fallidas
     — sin regresión alguna por la columna nueva.

## Resultado

Cambio de esquema y documentación correcto, aditivo y sin efecto en el comportamiento actual. La columna ya
está en la base real de QA, confirmado de forma independiente. La Parte B queda correctamente pendiente de la
S9-HU-23.3.

**Veredicto: apto para mergear a QA.**
