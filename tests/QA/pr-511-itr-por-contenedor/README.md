# Verificación QA — PR #511: los ITR pasan a «Por contenedor»

Relacionada con #470. Se unía después de la #509 (ya mergeada): el diff real de esta PR contra `QA` quedó en
un solo commit propio (`58e42ef`).

## Qué cambia

Solo texto de la unidad de cobro de los ITR, sin cambio de comportamiento de la aplicación (ningún cálculo
depende de la unidad, las cotizaciones no guardan copia):

- `database/scripts/S9-HU-15.7_itr_por_contenedor.sql` (nuevo): `UPDATE` transaccional e idempotente
  (`WHERE TipoServicio = 'ITR' AND Unidad <> 'Por contenedor'`), según la PR ya aplicado el 26-nov-2026 en
  `dbTarifario_Nexo_Pruebas.dbo`.
- `database/seeder/servicios_conexos.csv`: exactamente las 21 filas de ITR cambian de «Por estiba» a
  «Por contenedor»; las 11 de Almacenamiento y el resto no cambian — confirmado línea por línea con el diff.
- `docs/database/ORIGEN-Y-DECISIONES-SEEDER.md`: documenta el cambio de unidad, consistente con el seeder.

## Verificación hecha

1. **Script SQL leído completo**: transacción simple, filtro de idempotencia correcto, sin tocar
   Almacenamiento ni otros tipos de servicio.
2. **Diff del seeder revisado fila por fila**: las 21 filas de ITR (y solo esas) cambian la columna `Unidad`;
   ningún otro campo (precio, código, vigencia) se tocó.
3. **Código de pruebas revisado**: los únicos tests que mencionan «Por estiba»/«Por contenedor»
   (`clsPrecioVentaServicioConexoTests`, `clsEditarServicioConexoCommandTests`) crean sus propios datos de
   servicio conexo, no dependen del seeder real — consistente con lo que afirma la PR.
4. **Compilación real** (worktree aparte, Release): sin errores.
5. **Tests reales corridos contra la base real de QA**:
   - `Nexo.Domain.Tests`: 205/205.
   - `Nexo.Application.Tests`: 1419/1419.
   - `Nexo.Api.Tests` completa: 1221 superadas, 22 omitidas (igual que siempre), 0 fallidas.

## Resultado

Cambio de datos acotado y verificado exactamente (21 filas), sin efecto en el comportamiento actual ni en las
pruebas. Queda correctamente documentado lo que falta en otras issues (plantilla de Excel #471, formulario del
front).

**Veredicto: apto para mergear a QA.**
