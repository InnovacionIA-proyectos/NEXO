# Verificación QA — PR #459: vigencia de plaza propia como fecha HASTA

Cierra #457.

## Qué cambia

El motor de costeo leía `tbl_tarifas_plaza.Vigencia` como fecha **desde** (`Vigencia <= hoy`) y el front la
interpretaba como fecha **hasta**. Resultado: el front mostraba vigente una tarifa que el motor no proponía, y al
revés.

- `clsTarifaPlazaInternaAdapter.BuscarAsync` ahora usa `Vigencia >= hoy` (el día del vencimiento todavía vale).
- `hoy` se calcula en hora de Colombia (`clsFechaColombia`, UTC-5 fijo, sin horario de verano), no en UTC.
- Si no hay tarifa propia vigente, la vencida se devuelve en `Vencida` como referencia (antes siempre `null`),
  igual que con SAP.
- El detalle del candidato dice «vigente hasta AAAA-MM-DD» o «venció el AAAA-MM-DD».
- `CONTRATO.md` actualizado con el criterio de vigencia (fecha HASTA, hora Colombia).

## Verificación hecha

1. **Código real leído** (`clsTarifaPlazaInternaAdapter.cs`, `clsFechaColombia.cs`): confirma `Vigencia >= hoy`,
   cálculo de "hoy" con offset fijo `-5:00`, devolución de `Vencida` como referencia y los textos "vigente hasta"/
   "venció el" — exactamente lo que pide la issue #457.
2. **Tests reales corridos** (worktree aparte, contra la base real de QA `dbInformesAutomatizados_Pruebas`,
   esquema `db_NEXO`):
   - `Nexo.Domain.Tests`: 205/205.
   - `Nexo.Application.Tests`: 1320/1320.
   - `Nexo.Api.Tests` filtrado a `clsTarifaPlazaInternaE2ETests`: **11/11**, incluyendo:
     - vigencia futura → vigente
     - vigencia pasada → no vigente, queda como referencia en `Vencida`
     - el día del vencimiento todavía vale
     - vigente gana a vencida aunque valga menos
     - hora de Colombia: 01:00 UTC del día siguiente (8 p. m. Colombia) todavía vigente; 05:00 UTC
       (medianoche Colombia) ya vencida
     - el motor de costeo no autocostea con una tarifa vencida
3. **`CONTRATO.md`**: el diff agrega la nota de vigencia como fecha HASTA, consistente con el código; no cambia
   el contrato del API (mismo campo `vigencia`, formato `AAAA-MM-DD`).

## Resultado

Cumple los 5 criterios de aceptación obligatorios de la issue #457 y los 2 recomendados (vencida como referencia,
hora de Colombia). Sin cambios de base de datos. El seeder (`tarifas_plaza.csv`) se actualiza en un PR aparte,
según indica la propia PR.

**Veredicto: apto para mergear a QA.**
