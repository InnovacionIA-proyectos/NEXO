# Verificación QA — PR #524: municipio de origen y destino en servicios conexos y carga por lote

Cierra #485 (S9-HU-15.13). Usa las columnas que ya agregó la PR #520 (ya mergeada): esta PR es solo código,
sin cambios de esquema.

## Qué cambia

- `clsMunicipiosDelServicio`: define qué municipios exige cada tipo (Almacenamiento/ITR → origen; Acompañamiento
  → origen y destino; Precinto → ninguno), nunca se adivina por nombre.
- `clsServicioConexoDto`/catálogo: devuelve `origenMunicipioId`/`destinoMunicipioId`.
- Crear/editar: reciben los ids, los valida contra `tbl_municipios` (`400 MUNICIPIO_NO_ENCONTRADO`); al editar
  son opcionales (null = no se tocan).
- `POST /api/servicios-conexos/lote` (nuevo): crea los servicios ya verificados por el front, parcial
  (`{ creadas, omitidas: [{ fila, motivo }] }`), máx. 1.000, mensaje exacto de la issue
  («Fila N: el municipio de origen no está en el catálogo»).
- `importar-excel` no cambia (no toca municipios), como indica la PR.
- `clsNexoDbContext`: mapeo de las FK ya existentes (agregadas por #520) a `tbl_municipios`, `DeleteBehavior.Restrict`.

## Verificación hecha

1. **Issue #485 leída completa**: el alcance de esta PR es solo los 3 criterios de aceptación de
   S9-HU-15.13 (catálogo devuelve municipios, crear/editar/lote los guarda, fila inválida se rechaza con el
   mensaje exacto) — la lógica de filtrado por zona en los selectores del front es de otras issues
   (S9-HU-15.14/15), fuera de alcance aquí.
2. **Código real leído completo**: `clsMunicipiosDelServicio.Validar`/`ValidarOpcionales`, los comandos de
   crear/editar/lote y el mapeo del DbContext — consistentes con los 3 criterios.
3. **Riesgo de esquema descartado**: la PR no toca `ESQUEMA_NEXO.sql` porque las columnas y las llaves
   foráneas ya las agregó la PR #520 (verificado en su propia evidencia de QA).
4. **Tests nuevos revisados** (`clsServiciosConexosMunicipiosTests`): auto-contenidos (`Dispose` borra lo que
   crean), cubren Almacenamiento (solo origen), Acompañamiento (origen y destino), 400 con municipio faltante/
   inexistente, y Precinto sin municipio.
5. **Compilación y pruebas corridas sobre el estado real tras el merge** (`git merge-tree` + `commit-tree`,
   igual que en la verificación de la PR #523):
   - `Nexo.Domain.Tests`: 205/205.
   - `Nexo.Application.Tests`: 1573/1573.
   - `Nexo.Api.Tests` completa: **1298 superadas** (10 más que la base, coincide con los tests nuevos), 24
     omitidas (igual que siempre), **0 fallidas**.

## Resultado

Implementación acotada a los 3 criterios de aceptación de S9-HU-15.13, sin tocar esquema (reutiliza el de
#520), sin regresiones.

**Veredicto: apto para mergear a QA.**
