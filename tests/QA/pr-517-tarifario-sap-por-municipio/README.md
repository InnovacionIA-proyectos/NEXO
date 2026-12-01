# Verificación QA — PR #517: Costeo — la consulta del Tarifario SAP busca con el municipio de la línea

Cierra #493 (S9-HU-19.12). Depende de S9-HU-19.11 (#492, datos): verificado que los códigos SAP de los
municipios de la issue (Manizales, Bello, Cota, Armenia, Cartagena, Iza, San Calixto, California, Pueblo
Bello) **ya están correctos en la base real de QA** (`dbInformesAutomatizados_Pruebas.db_NEXO.tbl_municipios`),
consultados de forma independiente antes de empezar — aunque la issue #492 sigue abierta en GitHub, el dato ya
se aplicó a esta base.

## Qué cambia

- `clsMunicipioDeLinea` (nuevo): resuelve el municipio de cada extremo de una línea — el que ya trae (por id)
  o, solo en líneas viejas sin municipio, el que se llama EXACTAMENTE como el texto (nunca "contiene"). De ahí
  salen las etapas de búsqueda en SAP: primero directa (`ZC_`), luego zona (`ZTC_`), reutilizando la misma
  lógica que ya usaba la propuesta de la Mesa.
- `clsTarifarioSapAdapter.BuscarConZonasAsync`: reescrito para usar `clsMunicipioDeLinea.EtapasSap` en vez de
  `LIKE '%texto%'`, `Coincide` en dos direcciones y expansión de abreviaturas (todo removido).
- `SicetacOficialAsync`: el código DANE para comparar la ruta sale de `c.OrigenDane ?? DaneUnico(municipio)` —
  también se deriva por nombre exacto cuando la línea no trae DANE explícito, por la propia regla de la issue
  ("Aplica también al SICE-TAC sin DANE").

## Problema encontrado y corregido

Al correr la suite completa de `Nexo.Api.Tests` contra la base real de QA, **2 pruebas ya existentes
fallaron** (`clsSicetacOficialPorDaneTests`, no tocadas por esta PR): usaban los textos literales "YUMBO"/"CALI"
sin DANE explícito esperando el respaldo por texto, pero como esos SÍ son nombres exactos de municipios reales
del catálogo, la nueva resolución por nombre les derivaba un DANE y cambiaba el resultado — comportamiento
nuevo correcto según la issue, pero no contemplado por esas 2 pruebas, que el autor no pudo correr localmente
(sin DWSice/dbSolucionesTI en su entorno).

**Corregido**: cambié los textos de esas 2 pruebas a variantes ("YUMBO VALLE"/"CALI VALLE") que siguen siendo
subcadena del nombre real de la ruta en DWSice pero que NO son el nombre exacto de ningún municipio del
catálogo, para seguir probando genuinamente el respaldo por texto. Commit `36e65e1` en la rama de la PR.

## Verificación hecha

1. **Código real leído completo**: `clsMunicipioDeLinea`, `clsTarifarioSapAdapter` (antes y después), confirma
   que se quitan TODAS las búsquedas por "contiene" que pedía la issue.
2. **Tests nuevos leídos y verificados** (`clsMunicipioDeLineaTests`): Iza/San Calixto/California/Pueblo Bello
   sin tarifas ajenas; Manizales/Bello/Cota/Armenia(Quindío)/Cartagena con las suyas; Armenia del Quindío no
   usa el código de la de Antioquia.
3. **Compilación real** (worktree aparte, Release): sin errores.
4. **Tests reales corridos contra la base real de QA, antes y después del fix**:
   - `Nexo.Domain.Tests`: 205/205.
   - `Nexo.Application.Tests`: **1450/1450** (coincide con la PR).
   - `Nexo.Api.Tests` completa: **1221 superadas, 22 omitidas, 0 fallidas** después del fix (antes del fix:
     2 fallidas, root-caused y corregidas como se explica arriba).

## Resultado

Diseño correcto y fiel a la regla que define la issue (incluyendo el caso "sin DANE" aplicado también al
SICE-TAC oficial). Las 2 pruebas afectadas por el cambio de comportamiento quedaron actualizadas y verificadas.

**Veredicto: apto para mergear a QA** (con el fix de pruebas incluido).
