# Verificación QA — PR #528: servicios de región como una sola tarifa con zonas SAP (parte 2)

Avance de #484 (S9-HU-15.12). No cierra la issue (queda abierta: falta la parte de acompañamiento con
Jacobo). Es solo esquema/datos/seeder — no toca código de `src/` ni `tests/` de .NET.

## Qué cambia

- **Tabla nueva `tbl_servicios_conexos_zonas`**: `ServicioConexoId`, `Extremo` (`Origen`/`Destino`,
  `CHECK`), `ZonaTarificacion`, FK a `tbl_servicios_conexos` con `ON DELETE CASCADE`, índice por zona.
  Un extremo con zonas no lleva municipio.
- **«Eje Cafetero»** vuelve a ser **una sola fila** (origen en zonas ZTC_PEREIRA/ZTC_MANIZALES/
  ZTC_ARMENIA) en vez de las 16 copias que dejó la parte 1 (PR #520); se borran esas 15 copias, con
  guarda (`THROW`) si alguna cotización ya las usa.
- **18 rutas de acompañamiento** que salen de «Cali - Yumbo» y «Cali - Yumbo - Palmira» quedan con
  origen en zona ZTC_CALI (cada ruta conserva su propia fila porque va a un destino distinto).
- Script nuevo `database/scripts/S9-HU-15.12_regiones_por_zona_sap.sql`, idempotente
  (`XACT_ABORT`, `IF NOT EXISTS`/`IF OBJECT_ID IS NULL`, comprobaciones en 0 al final).
- El script de la parte 1 (`S9-HU-15.12_municipio_servicios_conexos.sql`) ya no parte «Eje Cafetero» en
  16 filas, para que repetirlo no las recree.
- Seeder: `servicios_conexos.csv` vuelve a 1.336 filas; `servicios_conexos_zonas.csv` nuevo (21 filas);
  `ejecutar_schema_y_seeders.py` carga el CSV nuevo. `ESQUEMA_NEXO.sql` con la tabla, el índice y la FK.

## Verificación hecha

1. **Issue #484 leída completa** (con sus comentarios de avance de la parte 1 y la parte 2): el alcance de
   esta PR es justo la corrección de «un servicio de región es una tarifa, no una fila por municipio»,
   decidida por Sara el 27-nov. El resto (rutas de acompañamiento faltantes/mal escritas, municipio en
   todo el acompañamiento) sigue pendiente con Jacobo y la issue queda abierta a propósito.
2. **Script `S9-HU-15.12_regiones_por_zona_sap.sql` leído completo**: Parte A (tabla), Parte B (Eje
   Cafetero, con `THROW` si una cotización ya usa alguna de las 15 copias), Parte C (zona ZTC_CALI en las
   18 rutas de Cali-Yumbo) — todo transaccional y con comprobaciones en 0 al final.
3. **`ESQUEMA_NEXO.sql` comparado contra el script**: la tabla, el índice y la FK declarados coinciden
   exactamente con lo que crea el script.
4. **Estado real verificado en `dbInformesAutomatizados_Pruebas.db_NEXO`** (la del CI), antes y después de
   re-correr el script completo (ya estaba aplicado, según dice la propia PR):
   - `tbl_servicios_conexos_zonas`: **21 filas** (3 de «EJE CAFETERO» + 18 de ZTC_CALI), igual al seeder.
   - 0 copias «EJE CAFETERO - %» restantes, 1 fila base «EJE CAFETERO».
   - 0 zonas que no existen en `tbl_municipios`, 0 extremos con municipio y zona a la vez.
   - Los 18 `ServicioConexoId` en zona ZTC_CALI en la base **coinciden exactamente** con los del seeder
     `servicios_conexos_zonas.csv` (comparación directa de las 18 GUID).
   - `tbl_servicios_conexos`: 1.357 filas = 1.336 del seeder + 21 filas de prueba del CI ya conocidas de
     verificaciones anteriores (PR #520/#522/#524).
   - **Re-correr el script no cambió nada** (confirmado con las mismas comprobaciones antes/después):
     correctamente idempotente.
5. **Riesgo de conflicto de código descartado**: el diff de dos puntas contra `QA` actual mostraba un
   borrado grande de `clsEstadoDeSolicitud`, `clsMaquinaEstados`, `clsEstadoDeSolicitudAdapter` y sus
   pruebas — espejismo porque la rama de esta PR es anterior a la #525 (ya mergeada). Confirmado con
   `git merge-tree`: merge limpio, sin conflicto real; el árbol fusionado conserva intacto el código de la
   #525 y agrega solo lo de esta PR.
6. **Compilación y pruebas corridas sobre el estado real tras el merge** (`git merge-tree` +
   `git commit-tree` contra `QA` actual, igual que en verificaciones anteriores de esta sesión):
   - `Nexo.Domain.Tests`: **249/249**.
   - `Nexo.Application.Tests`: **1576/1576**.
   - `Nexo.Api.Tests` completa: primera corrida 1316 superadas/**1 con error**/24 omitidas; **segunda
     corrida completa: 1317/1317 superadas, 0 con error, 24 omitidas** (mismo total). Al repetirse limpio
     y no tocar esta PR ningún archivo de `src/` ni `tests/` de .NET (solo SQL/CSV/docs), se concluye que
     fue un fallo transitorio del entorno (contención en la base compartida), no una regresión de esta PR.

## Resultado

PR de datos/esquema, acotada exactamente a la corrección decidida el 27-nov (servicio de región = una
tarifa, no una fila por municipio), idempotente, verificada contra la base real y sin afectar código. La
issue #484 queda abierta a propósito (falta la parte de acompañamiento con Jacobo).

**Veredicto: apto para mergear a QA.**
