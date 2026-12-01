# Base de datos de NEXO

Definición de la base de datos de NEXO y sus datos iniciales. La documentación de las tablas está
en [`docs/database/`](../docs/database/).

| | |
|---|---|
| Servidor | `10.10.40.85,1433` (SQL Server 2019) |
| Base | `dbTarifario_Nexo_Pruebas` |
| Esquema | `dbo` |
| Tablas | 46 |

## Ambientes

| Ambiente | Base | Esquema | Estado |
|---|---|---|---|
| Aplicación (QA desplegado) | `dbTarifario_Nexo_Pruebas` | `dbo` | En uso. Es la base propia: se creó con el esquema y los datos de esta carpeta (46 tablas y 44 llaves foráneas). |
| Pruebas del CI | `dbInformesAutomatizados_Pruebas` | `db_NEXO` | La usan las pruebas de integración del pipeline (secretos `TEST_DB_CONNECTION` y `DATABASE_ESQUEMA`). Fue la base de QA antes de pasar a la base propia. Sus tablas tienen la misma estructura que `esquema/ESQUEMA_NEXO.sql`, salvo 8 llaves foráneas que se quitaron a mano en septiembre. También guarda tablas de respaldo (`*_bak_20261019`) y `tbl_tarifas_sicetac`, que la aplicación ya no usa. |
| Local | la que indique `ConnectionStrings__Nexo` | el de `Database__Esquema` | `docker-compose.ci.yml` levanta una base `Nexo_Test` con el esquema `db_NEXO`. |

Este archivo, el esquema y los datos iniciales describen la base propia (`dbo`). Los cambios de
estructura se aplican en las dos bases (la propia y la del CI) para que no se separen; los cambios
de datos, solo en la base propia. Ver «Cambiar la estructura».

## Contenido de la carpeta

| Ruta | Qué es |
|---|---|
| `esquema/ESQUEMA_NEXO.sql` | DDL de las 47 tablas: columnas, llaves, `CHECK`, índices y trigger. Es la única definición del esquema. |
| `seeder/` | Datos iniciales: `datos_base_nexo.sql` (usuario de sistema, roles del portal y parámetros del score) y un CSV por cada catálogo. |
| `scripts/ejecutar_schema_y_seeders.py` | Crea las tablas y carga los datos iniciales en una base vacía. |
| `scripts/S<sprint>-HU-<n>_<tema>.sql` | Cambios a bases que ya existen: columnas, restricciones o datos de una historia. Su encabezado dice qué hace, en qué base se corre cada parte y si hay que repetirlo después de un despliegue. Se pueden correr más de una vez. |

## Documentación

| Documento | Qué es |
|---|---|
| [`DICCIONARIO-DATOS.md`](../docs/database/DICCIONARIO-DATOS.md) | Cada tabla: para qué sirve, sus columnas, llaves e índices y de dónde salen sus datos. |
| [`ORIGEN-Y-DECISIONES-SEEDER.md`](../docs/database/ORIGEN-Y-DECISIONES-SEEDER.md) | De dónde sale cada dato inicial y qué reglas se aplicaron. |

## Requisitos

- Acceso al servidor desde el equipo donde se ejecuta (red de la empresa o VPN).
- `sqlcmd` en el `PATH`.
- Autenticación de Windows con un usuario que pueda crear tablas en la base.
- Python 3 (solo librería estándar).

## Crear la base

Se hace una sola vez, contra una base vacía. Desde `database/`:

```bash
py scripts/ejecutar_schema_y_seeders.py --server 10.10.40.85,1433
```

El script:

1. Aplica `esquema/ESQUEMA_NEXO.sql`: crea las 47 tablas en el esquema `dbo`, con sus índices,
   llaves foráneas y el trigger de histórico de tarifas de plaza.
2. Aplica `seeder/datos_base_nexo.sql`: usuario de sistema, los 9 mapeos de rol del portal y los
   parámetros del score.
3. Carga los CSV de `seeder/` en el orden de sus llaves foráneas: municipios, bandas de peso, reglas
   Solo-SICETAC, tarifas de plaza, servicios conexos y sus zonas, alias, mapeo de vehículos, rangos de peso de
   contenedor, catálogo de carrocerías, configuraciones oficiales de vehículo y los términos
   generales del diccionario del cliente.

Las tablas de solicitudes, cotizaciones y demás historial quedan vacías. Las tablas que la
aplicación llena sola (rutas, clientes, usuarios y las configuraciones de vehículo que no son
las oficiales) se completan al usarla.

Opciones:

| Opción | Uso |
|---|---|
| `--solo-schema` | Solo crea las tablas. |
| `--solo-datos` | Solo carga los datos iniciales, sobre tablas ya creadas. Se puede repetir: `datos_base_nexo.sql` inserta solo lo que falta y cada CSV se carga solo si su tabla está vacía. |
| `--base <nombre>` | Base destino. Por defecto, `dbTarifario_Nexo_Pruebas`. |

Para usar otra base, use `--base`. Para
usar otro esquema no basta con eso: los `.sql` traen `[dbo]` escrito, así que hay que reemplazarlo
en `esquema/ESQUEMA_NEXO.sql` y `seeder/datos_base_nexo.sql`, y cambiar `NOMBRE_ESQUEMA_SQL` en el
script.

**Los CSV solo se cargan en tablas vacías.** Agregar filas a un CSV sirve para las bases nuevas; en
una base que ya tiene datos (como la base propia o la del CI) las filas nuevas se insertan a mano o desde la
aplicación.

**Precios de venta de los servicios conexos.** No se versionan: `servicios_conexos.csv` trae la
columna `PrecioVenta` vacía. Si existe `seeder/servicios_conexos_precios.local.csv` (archivo local,
ignorado por git), el script lo carga en su lugar. Ver [`ORIGEN-Y-DECISIONES-SEEDER.md`](../docs/database/ORIGEN-Y-DECISIONES-SEEDER.md).
## Conectar la aplicación

La aplicación lee dos variables de entorno:

| Variable | Valor |
|---|---|
| `ConnectionStrings__Nexo` | Cadena de conexión a la base, con el usuario de la aplicación. No se escribe en el repositorio. |
| `Database__Esquema` | El esquema de NEXO en esa base: `dbo` en la base propia, `db_NEXO` en la base de las pruebas del CI (ver «Ambientes»). Es obligatoria: el código no tiene valor por defecto. |

El usuario de la aplicación solo necesita leer y escribir datos (`db_datareader` y
`db_datawriter`). El esquema lo aplica una persona, no la aplicación.

## Cambiar un catálogo inicial

Se edita el CSV correspondiente de `seeder/` (o `datos_base_nexo.sql`) y se documenta el cambio en
[`ORIGEN-Y-DECISIONES-SEEDER.md`](../docs/database/ORIGEN-Y-DECISIONES-SEEDER.md). Esto solo afecta a las bases que se creen después;
en una base en uso, el catálogo se modifica desde la aplicación o con un script puntual.

Los CSV van en UTF-8 sin BOM y con las columnas en el mismo orden que su tabla en
`ESQUEMA_NEXO.sql`. La excepción es `mapeo_vehiculos.csv`: lo leen las pruebas del backend por
posición, igual que `rangos_peso_contenedor.csv`, así que en esos dos se conservan las columnas y su
orden actual.

## Cambiar la estructura

El esquema no tiene migraciones. Para un cambio de estructura:

1. Edite `esquema/ESQUEMA_NEXO.sql` para que siga describiendo el esquema completo.
2. Escriba el `ALTER` equivalente en un script de `scripts/` (`S<sprint>-HU-<n>_<tema>.sql`), de forma
   que se pueda ejecutar más de una vez sin error.
3. Aplique ese script a mano en la base propia (`dbo`) y en la del CI (`db_NEXO`, reemplazando
   `[dbo]` por `[db_NEXO]`).
4. Actualice [`DICCIONARIO-DATOS.md`](../docs/database/DICCIONARIO-DATOS.md) y, si cambia un CSV,
   [`ORIGEN-Y-DECISIONES-SEEDER.md`](../docs/database/ORIGEN-Y-DECISIONES-SEEDER.md).

En `ESQUEMA_NEXO.sql` la columna nueva va en el lugar que le corresponde por lógica; en una base
existente el `ALTER` la agrega al final de la tabla. La aplicación lee las columnas por nombre, así
que esa diferencia de orden no la afecta.

No borre y recree tablas que ya tengan datos de operación.
