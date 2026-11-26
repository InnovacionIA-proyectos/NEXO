# Verificación QA — PR #516: Biblioteca — filtros de origen y destino en el API

Cierra #468 (S9-HU-39.1).

## Qué cambia

- **Matriz SICE-TAC**: parámetros `origen`/`destino` con código DANE; `clsFiltroDeRuta.CodigoDeMatriz` le
  quita los ceros iniciales al parámetro (la matriz los guarda sin ellos) y compara exacto contra la columna,
  sin convertirla (1,7 M filas).
- **Tarifas de plaza e Histórico SAP**: parámetros `origen`/`destino` con el id del municipio;
  `clsFiltroDeRuta.ResolverSap` saca del catálogo sus códigos `ZC_`/`ZTC_` y `FiltrarPorRuta` filtra por
  igualdad exacta (`Contains` de la lista de códigos, nunca `string.Contains`) — así «Iza» no trae las de
  «Manizales». Un municipio sin código SAP da lista vacía → cero filas (no se apaga el filtro). Id inexistente
  → `400 MUNICIPIO_NO_ENCONTRADO`. Cada fila trae `esDeZona`.
- `CONTRATO.md` actualizado.

## Verificación hecha

1. **Código real leído completo**: `clsFiltroDeRuta`, los dos query handlers de SAP, `clsSapHistoricoAdapter`
   (`FiltrarPorRuta`, comparación exacta) y `clsBibliotecaSicetacAdapter` — los 7 criterios de aceptación de
   la issue #468 se verifican en el código (igualdad exacta, solo-origen, solo-destino, `q` intacto, `esDeZona`,
   400 con municipio inexistente, ningún "contiene").
2. **Tests nuevos leídos completos** (`clsFiltroDeRutaSapTests`): casos en memoria (Bogotá→Medellín con
   directas y de zona, solo origen, solo destino, Iza-vs-Manizales, municipio sin código SAP) más los de
   integración contra las bases reales, con saltos explícitos y documentados cuando el entorno no tiene datos.
3. **Compilación real** (worktree aparte, Release): sin errores.
4. **Tests reales corridos contra la base real de QA, incluidos los que el autor no pudo correr localmente**
   (tenía configuradas `ConnectionStrings__DwSice`/`ConnectionStrings__DbSolucionesTi` en este entorno):
   - `Nexo.Domain.Tests`: 205/205.
   - `Nexo.Application.Tests`: **1440/1440** (coincide con la PR).
   - `Nexo.Api.Tests` completa: **1228 superadas**, 24 omitidas (22 de siempre + 2 nuevas), **0 fallidas**.
   - Las 2 omitidas nuevas (`El_historico_filtrado...`/`La_plaza_filtrada...de_Bogota_a_Medellin`) se
     confirmaron con el log detallado: `tblSAPTarifasLog` tiene **0 filas** en esta base de QA — el mecanismo
     de salto (`clsHechoConHistoricoSapReal`, ya existente en el repo) funciona como se espera y explica por
     qué, no es una falla del código. La prueba de la matriz SICE-TAC con y sin cero inicial (código real con
     datos reales) **sí corrió y pasó**.

## Resultado

Diseño correcto (comparación exacta, nunca "contiene"), cumple los 7 criterios de aceptación de la issue,
documentación consistente.

**Veredicto: apto para mergear a QA.**
