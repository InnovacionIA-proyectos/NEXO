# Verificación QA — PR #521: líneas con retorno de contenedor guardadas con 1+1 pasan a 4+4

Relacionada con #481 (S9-HU-14.5). Solo guarda en el repositorio un script de corrección de datos que ya se
aplicó a `dbTarifario_Nexo_Pruebas` (la base en uso); no se corre en la base del CI ni cambia código.

## Qué cambia

Script `S9-HU-14.5_horas_retorno_contenedor.sql`: corrige a 4+4 las líneas de Cupo, Carga suelta y
Extradimensionado con retorno de contenedor que quedaron en 1+1 (el mínimo correcto del tramo CON carga; el
1+1 del retorno vacío se calcula aparte). Solo toca solicitudes abiertas (Pendiente/EnCosteo/Autocosteada),
nunca Entregadas/Descartadas ni líneas de Devolución de contenedor (donde 1+1 sí es correcto).

## Verificación hecha

1. **Script SQL leído completo**: transaccional, idempotente (solo toca líneas que siguen en 1+1), con
   `OUTPUT` para listar las líneas con flete automático que el backend debe recostear, y una comprobación
   final que debe dar 0.
2. **Sin cambios de esquema ni de código**: no aplica verificar columnas en la base del CI (la propia PR
   aclara que no se corre ahí).
3. **Compilación real** (worktree aparte, Release): sin errores.
4. **Tests reales corridos contra la base real de QA** (sin cambios esperados, ya que esta PR no toca código
   ni esquema):
   - `Nexo.Domain.Tests`: 205/205.
   - `Nexo.Application.Tests`: 1467/1467.
   - `Nexo.Api.Tests` completa: 1247 superadas, 24 omitidas, 0 fallidas.

## Resultado

Script de corrección de datos correcto y seguro (transaccional, acotado, no toca lo ya entregado), sin
impacto en código ni pruebas.

**Veredicto: apto para mergear a QA.**
