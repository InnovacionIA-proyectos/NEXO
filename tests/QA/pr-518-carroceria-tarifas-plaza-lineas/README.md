# Verificación QA — PR #518: columna «Carrocería» en tarifas de plaza y en las líneas

Relacionada con #490 (S9-HU-19.8). Se unía después de la #514 (ya mergeada): el diff real contra `QA` quedó
en 2 commits propios (datos + docs).

## Qué cambia

Solo esquema, datos y documentación, sin cambio de comportamiento (el backend de hoy ignora la columna hasta
la S9-HU-19.9/#491):

- `tbl_tarifas_plaza`, `tbl_tarifas_plaza_historico`, `tbl_lineas_solicitud`: columna `Carroceria nvarchar(100)
  NULL`.
- `UQ_tarifas_plaza_dimensiones` pasa de 7 a 8 columnas (suma `Carroceria`): una tarifa sin carrocería aplica
  a cualquiera; dos tarifas sin carrocería e iguales en lo demás siguen siendo duplicadas (comportamiento
  específico de SQL Server: NULL cuenta como valor igual a sí mismo dentro de una restricción UNIQUE
  compuesta, a diferencia de Postgres/Oracle).
- `TRG_tarifas_plaza_historico`: copia la carrocería anterior y dispara también cuando solo cambia ella.
- Script `S9-HU-19.8_carroceria_tarifas_plaza_y_lineas.sql`: Parte A (estructura, idempotente) y Parte B
  (llena líneas existentes: Contenedor → `PORTACONTENEDORES`, con vehículo → la carrocería de su
  configuración), con sus propias comprobaciones de consistencia (ambas deben dar 0).
- `database/seeder/tarifas_plaza.csv` con la columna vacía en las 107 filas.
- Documentación (esquema, diccionario, `ORIGEN-Y-DECISIONES-SEEDER.md`, y un segundo commit que corrige
  varios documentos que decían que QA seguía en `dbInformesAutomatizados_Pruebas.db_NEXO` cuando la app ya usa
  `dbTarifario_Nexo_Pruebas`).

## Verificación hecha

1. **Script SQL leído completo**: Parte A idempotente (3 columnas + restricción + trigger, cada paso con su
   propio `IF`/comprobación), Parte B transaccional y acotada a líneas vacías, con 2 verificaciones de
   consistencia incluidas en el propio script.
2. **Las 3 columnas confirmadas en la base real de QA** (`dbInformesAutomatizados_Pruebas.db_NEXO`):
   `COL_LENGTH` devuelve `200` (bytes, `nvarchar(100)`) en las 3 tablas — existen, verificado de forma
   independiente.
3. **Comportamiento de la restricción UNIQUE de 8 columnas verificado empíricamente** contra la base real,
   dentro de una transacción con `ROLLBACK` al final (sin dejar datos): insertar dos filas con las mismas 7
   dimensiones y `Carroceria = NULL` **sí** viola `UQ_tarifas_plaza_dimensiones` — confirma la afirmación de
   la PR de que dos tarifas sin carrocería e iguales en lo demás siguen contando como duplicadas.
4. **Compilación real** (worktree aparte, Release): sin errores.
5. **Tests reales corridos contra la base real de QA** (con las columnas ya presentes):
   - `Nexo.Domain.Tests`: 205/205.
   - `Nexo.Application.Tests`: 1419/1419.
   - `Nexo.Api.Tests` completa: 1221 superadas, 22 omitidas, 0 fallidas — sin regresión por las columnas
     nuevas (el backend de hoy no las conoce, así que no cambia ningún resultado).

## Resultado

Cambio de esquema/datos aditivo, bien acotado, con sus propias comprobaciones de consistencia incluidas en el
script, y el supuesto de SQL Server sobre NULLs en restricciones UNIQUE compuestas confirmado empíricamente.

**Veredicto: apto para mergear a QA.**
