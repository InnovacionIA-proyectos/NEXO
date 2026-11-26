# Verificación QA — PR #520: municipio en los servicios conexos (parte 1)

Relacionada con #484 (S9-HU-15.12, parte 1; desbloquea la #485/S9-HU-15.13). Sin cambio de comportamiento del
backend (no conoce las columnas nuevas todavía).

## Qué cambia

- `tbl_servicios_conexos`: columnas `OrigenMunicipioId`/`DestinoMunicipioId` (`int NULL`), llave foránea a
  `tbl_municipios` e índice en cada una. `NULL` = sin municipio (precinto, cuya ruta es un tipo).
- Script `S9-HU-15.12_municipio_servicios_conexos.sql`, en 3 partes idempotentes y transaccionales:
  - **Parte A**: estructura (columnas, FKs, índices), cada paso guardado por su propio `IF`.
  - **Parte B**: borra 2 filas de prueba (`Almacenamiento Pereira`/`Armenia`, creadas el 17-nov, sin
    cotizaciones que las usen — el `DELETE` verifica `NOT EXISTS` contra `tbl_cotizacion_conexos` antes de
    borrar) y corrige el precio de Almacenamiento Medellín a 36.486,52.
  - **Parte C**: liga 8 tarifas de almacenamiento + 21 de ITR a su municipio, y agrega "Eje Cafetero" como 16
    filas (una por municipio), cada una con su propio Id fijo salvo la original (Pereira).
- `database/seeder/servicios_conexos.csv`, esquema, diccionario y origen del seeder actualizados.

## Verificación hecha

1. **Script SQL leído completo**: las 3 partes son idempotentes (cada `ALTER`/`INSERT`/`UPDATE` guardado por
   su `IF`/condición), transaccionales, y el borrado de las filas de prueba está protegido contra borrar algo
   en uso.
2. **Estado verificado de forma independiente contra la base real de QA**
   (`dbInformesAutomatizados_Pruebas.db_NEXO.tbl_servicios_conexos`): columnas `OrigenMunicipioId`/
   `DestinoMunicipioId` existen (`int`), las 2 filas de prueba ya no están, Almacenamiento Medellín en
   `36486.52` exacto, 45 filas con municipio de origen (8+21+16, coincide), total 1.372 filas — todo
   consistente con lo que afirma la PR.
3. **Riesgo de conflicto descartado**: el diff contra `QA` parecía revertir los cambios de `Carroceria`
   (#518) y `NombreComercial` (#514) en `ESQUEMA_NEXO.sql` porque esta rama se creó antes de esas PRs.
   Verificado con `git merge-tree` que el merge real a 3 vías conserva los tres conjuntos de columnas sin
   conflicto.
4. **Compilación real** (worktree aparte, Release): sin errores.
5. **Tests reales corridos contra la base real de QA**:
   - `Nexo.Domain.Tests`: 205/205.
   - `Nexo.Application.Tests`: 1440/1440.
   - `Nexo.Api.Tests` completa: 1224 superadas, 22 omitidas, 0 fallidas — sin regresión.

## Resultado

Cambio de datos/esquema acotado, verificado cifra por cifra contra la base real, sin conflicto con las otras
PRs de datos ya mergeadas.

**Veredicto: apto para mergear a QA.**
