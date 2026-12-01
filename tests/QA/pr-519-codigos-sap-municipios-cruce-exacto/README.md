# Verificación QA — PR #519: catálogo de municipios — códigos SAP y zonas con cruce exacto

Cierra #492 (S9-HU-19.11, prioridad alta). Esta es la corrección de datos que esperaba la PR #517 (ya
mergeada); según su propio cuerpo, ya estaba aplicada en la base real de QA antes de que #517 se mergeara —
confirmado de forma independiente en ese momento y vuelto a confirmar aquí.

## Qué cambia

Solo datos y documentación, sin cambio de comportamiento del backend:

- `database/scripts/S9-HU-19.11_codigos_sap_municipios.sql`: Parte A (3 corregimientos nuevos — Mingueo,
  Nueva Colonia, Zaragoza — con Id fijo 3805-3807, `SET IDENTITY_INSERT`, idempotente por `CodigoDane`+`Pais`)
  y Parte B (corrige 200 municipios: código, zona o los dos; solo toca los que difieren).
- `database/seeder/municipios.csv` y `municipios_revision_codigos_sap.csv` (las 42 decisiones manuales de
  Sara) con los mismos valores.
- Metodología: cruce EXACTO contra `dbSolucionesTI` de producción (575 códigos ZC_ de `tblSAPTarifas`,
  `tblSAPTarifasLog` y `tblZonasTarificacionRelacion`, comparados contra el nombre completo de
  `tblSAPDANE`), nunca «contiene», con expansión previa de abreviaturas SAP (S/STA/STO/PTO/NVA).

## Verificación hecha

1. **Script SQL leído completo**: Parte A idempotente (verifica por `CodigoDane`+`Pais` antes de insertar),
   Parte B transaccional, corrige solo lo que difiere.
2. **Conteos verificados de forma independiente contra la base real de QA**
   (`dbInformesAutomatizados_Pruebas.db_NEXO.tbl_municipios`), consultados directamente, sin depender de lo
   que dice la PR: **total=3807, con código ZC=575, con zona ZTC=127, los 3 corregimientos nuevos presentes
   (Id 3805-3807), 0 códigos ZC duplicados** (confirma "un código va a un solo municipio") — coincide
   exactamente con lo que afirma la PR.
3. **Casos puntuales de la issue #492 ya verificados en la verificación de la PR #517** (Manizales, Bello,
   Cota, Armenia del Quindío, Cartagena con su código correcto; Iza, San Calixto, California, Pueblo Bello
   sin código ajeno).
4. **Compilación real** (worktree aparte, Release): sin errores.
5. **Tests reales corridos contra la base real de QA**:
   - `Nexo.Domain.Tests`: 205/205.
   - `Nexo.Application.Tests`: 1419/1419.
   - `Nexo.Api.Tests` completa: 1221 superadas, 22 omitidas, 0 fallidas — sin regresión (los datos ya estaban
     aplicados antes de correr la suite).

## Resultado

Corrección de datos ya aplicada y verificada contra la base real de QA, con cruce exacto documentado y
trazable (42 decisiones manuales incluidas como CSV aparte).

**Veredicto: apto para mergear a QA.**
