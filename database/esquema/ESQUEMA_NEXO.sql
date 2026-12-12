-- =============================================================================
-- Esquema de base de datos de NEXO (SQL Server 2019)
-- =============================================================================
-- Base: dbTarifario_Nexo_Pruebas   Esquema: dbo   Servidor: 10.10.40.85,1433
-- Hoy QA todavía opera en dbInformesAutomatizados_Pruebas, esquema db_NEXO, con esta
-- misma estructura; el paso de QA a la base propia está pendiente. Ver README («Ambientes»).
--
-- Este archivo es la única definición del esquema. El proyecto no usa migraciones
-- de EF Core: se ejecuta completo, una sola vez, contra una base vacía. Un cambio de
-- estructura se hace editando este archivo y aplicando a mano el ALTER equivalente en
-- cada base que ya exista.
--
-- Lo ejecuta una persona con permisos para crear tablas, no la aplicación:
--   py scripts/ejecutar_schema_y_seeders.py --server 10.10.40.85,1433
-- (crea las tablas y carga los datos iniciales; ver ../README.md).
--
-- La aplicación lee el esquema de la variable Database__Esquema: dbo en la base propia,
-- db_NEXO en el QA actual.
--
-- Orden del archivo:
--   1. Tablas, agrupadas por módulo, cada una con un comentario de su objetivo.
--      Las columnas van en orden lógico (llave, referencias, datos, estado y auditoría),
--      no en el orden en que se fueron agregando. La aplicación las lee por nombre.
--   2. Índices. Van antes que las llaves foráneas porque algunas apuntan a un índice
--      único y no a la llave primaria (OutboxMessage -> InboxState(MessageId,
--      ConsumerId), tbl_rangos_peso_contenedor -> tbl_mapeo_vehiculo_tarifario
--      (TipoVehiculo)), y SQL Server exige que ese índice ya exista.
--   3. Llaves foráneas. Van aparte porque varias tablas se referencian entre sí
--      (por ejemplo, tbl_cotizaciones y tbl_tarifas_historicas).
--   4. Triggers. Cada CREATE TRIGGER va en su propio lote (GO antes y después).
--
-- Collation de la base: Modern_Spanish_CI_AS. Nivel de compatibilidad: 130.
-- =============================================================================

-- Los índices filtrados (WHERE ...) exigen estas opciones. SSMS y DBeaver las traen
-- activas; sqlcmd no, por eso se fijan aquí.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- =============================================================================
-- 1. TABLAS
-- =============================================================================

-- --- Identidad y autorización -------------------------------------------------
-- No hay login propio: la identidad la resuelve el portal de la Administración
-- (X-Portal-Usuario-Id en cada petición, ver docs/contrato-integracion). Estas
-- dos tablas son la copia local de esa identidad y la traducción de sus roles.

-- Cuenta local de cada persona que ha entrado a Nexo: nombre, email,
-- uno de los 6 roles de Nexo y (si vino del portal real) su IdentidadPortalId.
CREATE TABLE [dbo].[tbl_usuarios] (
    [Id] uniqueidentifier NOT NULL,
    [IdentidadPortalId] bigint NULL,
    [Nombre] nvarchar(200) NOT NULL,
    [Email] nvarchar(256) NOT NULL,
    [Rol] nvarchar(40) NOT NULL,
    [Activo] bit NOT NULL DEFAULT (CONVERT([bit],(1))),
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_usuarios] PRIMARY KEY ([Id])
);

-- Traduce el rol/permiso tal como lo nombra el portal (por id o por texto) a
-- uno de los 6 roles de Nexo. Sin esta fila, el usuario se autentica pero
-- queda sin rol (403, nunca 401 — ver IdentidadPortalAuthenticationHandler).
CREATE TABLE [dbo].[tbl_mapeo_rol_portal] (
    [Id] uniqueidentifier NOT NULL,
    [IdRolPortal] bigint NULL,
    [DescripcionRolPortal] nvarchar(200) NULL,
    [Rol] nvarchar(40) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL
    , CONSTRAINT [PK_mapeo_rol_portal] PRIMARY KEY ([Id])
);

-- --- Catálogos base ------------------------------------------------------------
-- Maestros que el resto del sistema referencia: a quién se le cobra, entre qué
-- ciudades, en qué tipo de vehículo y con qué servicios adicionales.

-- Cliente al que se le cotiza el flete (razón social, NIT único, teléfonos).
CREATE TABLE [dbo].[tbl_clientes] (
    [Id] uniqueidentifier NOT NULL,
    [Nombre] nvarchar(200) NOT NULL,
    [Nit] nvarchar(20) NOT NULL,
    [RazonSocial] nvarchar(250) NULL,
    [Telefonos] nvarchar(max) NULL,
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_clientes] PRIMARY KEY ([Id])
);

-- Par origen-destino (único por par) sobre el que se cotiza y se cargan tarifas.
CREATE TABLE [dbo].[tbl_rutas] (
    [Id] uniqueidentifier NOT NULL,
    [Origen] nvarchar(150) NOT NULL,
    -- Código DANE real del Origen/Destino (FK a tbl_municipios), NULL en
    -- rutas creadas antes de que se guardara el municipio o cuyo texto no resolvió contra el catálogo.
    [OrigenMunicipioId] int NULL,
    [Destino] nvarchar(150) NOT NULL,
    [DestinoMunicipioId] int NULL,
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_rutas] PRIMARY KEY ([Id])
);

-- Tipo/carrocería/rango de peso del vehículo que puede prestar el servicio.
CREATE TABLE [dbo].[tbl_configuraciones_vehiculo] (
    [Id] uniqueidentifier NOT NULL,
    [TipoVehiculo] nvarchar(100) NOT NULL,
    [Carroceria] nvarchar(100) NULL,
    [RangoPeso] nvarchar(50) NULL,
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [EsCatalogoOficial] bit NOT NULL DEFAULT (CONVERT([bit],(0))), -- Fila que calza con un código canónico del Cubicador
    [Descartada] bit NOT NULL CONSTRAINT [DF_configuraciones_vehiculo_Descartada] DEFAULT ((0)) -- Fila en cuarentena que un humano descartó en la bandeja de normalización (sale de la bandeja, no se borra)
    , CONSTRAINT [PK_configuraciones_vehiculo] PRIMARY KEY ([Id])
);

-- Diccionario de apodos/variantes de texto libre:
-- traduce lo que la gente escribe ("TMULA", "40HC") al código oficial que ya
-- comparten Nexo y el Cubicador (TipoVehiculo) o al catálogo de SAP
-- (tblSAPClaseContenedor). TipoElemento distingue los dos catálogos porque
-- Codigo no es una FK — es texto, para no depender de una fila específica de
-- tbl_configuraciones_vehiculo (esa tabla no tiene una fila "oficial" única
-- por tipo, ver docs/database/ORIGEN-Y-DECISIONES-SEEDER.md).
CREATE TABLE [dbo].[tbl_alias_elementos] (
    [Id] uniqueidentifier NOT NULL,
    [Alias] nvarchar(100) NOT NULL,
    [AliasNormalizado] nvarchar(100) NOT NULL,
    [TipoElemento] nvarchar(20) NOT NULL,
    [Codigo] nvarchar(20) NOT NULL,
    [Activo] bit NOT NULL DEFAULT (CONVERT([bit],(1))),
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_alias_elementos] PRIMARY KEY ([Id])
    , CONSTRAINT [UQ_alias_elementos_AliasNormalizado] UNIQUE ([AliasNormalizado])
);

-- Términos y conceptos que usa cada cliente en sus archivos: cómo se traduce cada palabra suya a lo que entiende NEXO.
-- Tipo = columna (encabezado -> campo de NEXO), unidad (kg o t) o valor (valor de una columna categórica; Contexto dice de qué
-- campo). ClienteId NULL = aplica a todos los clientes. Complementa a tbl_alias_elementos (sinónimos GLOBALES de vehículos y
-- contenedores): lo propio de un cliente vive aquí, y Concepto no se valida contra el catálogo oficial (el Turbo de un cliente
-- puede ser 2_7, que el catálogo no tiene).
CREATE TABLE [dbo].[tbl_diccionario_cliente] (
    [Id] uniqueidentifier NOT NULL,
    [ClienteId] uniqueidentifier NULL,
    [Termino] nvarchar(200) NOT NULL,
    [TerminoNormalizado] nvarchar(200) NOT NULL,
    [Tipo] nvarchar(20) NOT NULL,
    [Concepto] nvarchar(100) NOT NULL,
    [Contexto] nvarchar(50) NULL,
    [Ejemplo] nvarchar(500) NULL,
    [Activo] bit NOT NULL CONSTRAINT [DF_diccionario_cliente_Activo] DEFAULT (1),
    [CreatedAt] datetimeoffset NOT NULL CONSTRAINT [DF_diccionario_cliente_CreatedAt] DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NULL
    , CONSTRAINT [PK_diccionario_cliente] PRIMARY KEY ([Id])
    , CONSTRAINT [CK_diccionario_cliente_Tipo] CHECK ([Tipo] IN (N'columna', N'unidad', N'valor'))
    , CONSTRAINT [CK_diccionario_cliente_Contexto] CHECK (
        ([Tipo] = N'valor' AND [Contexto] IS NOT NULL) OR ([Tipo] <> N'valor' AND [Contexto] IS NULL))
);

-- Desglose de columnas mezcladas guardado por cliente (S9-HU-34.17): lo que la persona confirma al desglosar los textos compuestos de una columna
-- de un cliente («Turbo Hasta 4.5 ton» -> vehículo 2L2 y peso 4500), por cliente y por campo de NEXO al que se mapeó la columna. Valores es un
-- objeto JSON { clave: valor } con las claves de la ventana de desglose del front y los valores como texto.
CREATE TABLE [dbo].[tbl_desgloses_cliente] (
    [Id] uniqueidentifier NOT NULL,
    [ClienteId] uniqueidentifier NOT NULL,
    [Campo] nvarchar(50) NOT NULL,
    [Texto] nvarchar(150) NOT NULL,
    [TextoNormalizado] nvarchar(150) NOT NULL,
    [Valores] nvarchar(max) NOT NULL,
    [CreadoPor] uniqueidentifier NULL,
    [ActualizadoPor] uniqueidentifier NULL,
    [CreatedAt] datetimeoffset NOT NULL CONSTRAINT [DF_desgloses_cliente_CreatedAt] DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NULL
    , CONSTRAINT [PK_desgloses_cliente] PRIMARY KEY ([Id])
    , CONSTRAINT [CK_desgloses_cliente_Valores] CHECK (ISJSON([Valores]) = 1)
);

-- La explicación de la persona sobre cómo leer los textos de una columna de un cliente, una por cliente y campo.
CREATE TABLE [dbo].[tbl_instrucciones_desglose_cliente] (
    [Id] uniqueidentifier NOT NULL,
    [ClienteId] uniqueidentifier NOT NULL,
    [Campo] nvarchar(50) NOT NULL,
    [Instrucciones] nvarchar(4000) NOT NULL,
    [CreadoPor] uniqueidentifier NULL,
    [ActualizadoPor] uniqueidentifier NULL,
    [CreatedAt] datetimeoffset NOT NULL CONSTRAINT [DF_instrucciones_desglose_cliente_CreatedAt] DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NULL
    , CONSTRAINT [PK_instrucciones_desglose_cliente] PRIMARY KEY ([Id])
);

-- Mapeo de columnas ya confirmado para un formato de Excel de un cliente. Se reconoce por FirmaEncabezados (SHA-256 de los
-- encabezados normalizados y en orden); si llega un Excel con la misma firma se aplica la plantilla sin llamar a la IA.
-- Encabezados y Columnas son JSON. Complementa a tbl_diccionario_cliente (vocabulario término por término, pista para la IA
-- cuando no hay plantilla).
CREATE TABLE [dbo].[tbl_plantillas_mapeo_cliente] (
    [Id] uniqueidentifier NOT NULL,
    [ClienteId] uniqueidentifier NOT NULL,
    [Nombre] nvarchar(100) NULL,
    [FirmaEncabezados] nvarchar(64) NOT NULL,
    [Encabezados] nvarchar(max) NOT NULL,
    [Columnas] nvarchar(max) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL CONSTRAINT [DF_plantillas_mapeo_cliente_CreatedAt] DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NULL
    , CONSTRAINT [PK_plantillas_mapeo_cliente] PRIMARY KEY ([Id])
    , CONSTRAINT [CK_plantillas_mapeo_cliente_Encabezados] CHECK (ISJSON([Encabezados]) = 1)
    , CONSTRAINT [CK_plantillas_mapeo_cliente_Columnas] CHECK (ISJSON([Columnas]) = 1)
);

-- Receta de lectura del Excel de un cliente: dónde están los encabezados y los datos de cada hoja, tablas cruzadas, hojas que se
-- usan. La propone la IA y la persona la confirma sobre una vista previa. Huella son los títulos de la parte alta del archivo
-- (arreglo JSON de textos normalizados): con ella se reconoce otro archivo del mismo formato y se lee con la receta sin llamar a la
-- IA; si el formato cambia, la receta y las Instrucciones sirven de contexto a la IA. Receta y Huella son JSON.
CREATE TABLE [dbo].[tbl_recetas_lectura_cliente] (
    [Id] uniqueidentifier NOT NULL,
    [ClienteId] uniqueidentifier NOT NULL,
    [Nombre] nvarchar(100) NULL,
    [Receta] nvarchar(max) NOT NULL,
    [Huella] nvarchar(max) NOT NULL,
    [Instrucciones] nvarchar(4000) NULL,
    [Usos] int NOT NULL CONSTRAINT [DF_recetas_lectura_cliente_Usos] DEFAULT (0),
    [UltimoUsoAt] datetimeoffset NULL,
    [CreadoPor] uniqueidentifier NULL,
    [CreatedAt] datetimeoffset NOT NULL CONSTRAINT [DF_recetas_lectura_cliente_CreatedAt] DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NULL
    , CONSTRAINT [PK_recetas_lectura_cliente] PRIMARY KEY ([Id])
    , CONSTRAINT [CK_recetas_lectura_cliente_Receta] CHECK (ISJSON([Receta]) = 1)
    , CONSTRAINT [CK_recetas_lectura_cliente_Huella] CHECK (ISJSON([Huella]) = 1)
);

-- Código de cada tipo de vehículo en SICE-TAC (CONFIGURACION de tblRutasSicetac) y en Plaza/SAP (el mismo para tblSAPTarifas
-- y tbl_tarifas_plaza). Global, no por cliente. Parte del TipoVehiculo ya resuelto por tbl_alias_elementos. CodigoPlazaSap NULL
-- = sin tarifa de plaza. Datos iniciales: ../seeder/mapeo_vehiculos.csv.
CREATE TABLE [dbo].[tbl_mapeo_vehiculo_tarifario] (
    [Id] uniqueidentifier NOT NULL,
    [TipoVehiculo] nvarchar(20) NOT NULL,
    [CodigoSicetac] nvarchar(20) NOT NULL,
    [NombreSicetac] nvarchar(200) NULL,
    [CodigoPlazaSap] nvarchar(20) NULL,
    [NombreTarifasPlaza] nvarchar(100) NULL,
    [Verificacion] nvarchar(500) NULL,
    [Activo] bit NOT NULL CONSTRAINT [DF_mapeo_vehiculo_tarifario_Activo] DEFAULT (1),
    [CreatedAt] datetimeoffset NOT NULL CONSTRAINT [DF_mapeo_vehiculo_tarifario_CreatedAt] DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NULL
    , CONSTRAINT [PK_mapeo_vehiculo_tarifario] PRIMARY KEY ([Id])
);

-- Qué vehículo lleva un contenedor de 20 o 40 pies según su peso. TipoVehiculo es el código de NEXO, el mismo de
-- tbl_mapeo_vehiculo_tarifario (llave foránea hacia su índice único). Se escoge
-- la fila de menor PesoMaximo que alcance para el peso. Datos iniciales: ../seeder/rangos_peso_contenedor.csv.
CREATE TABLE [dbo].[tbl_rangos_peso_contenedor] (
    [Id] uniqueidentifier NOT NULL,
    [Contenedor] int NOT NULL,
    [TipoVehiculo] nvarchar(20) NOT NULL,
    [PesoMaximo] int NOT NULL,
    [Activo] bit NOT NULL CONSTRAINT [DF_rangos_peso_contenedor_Activo] DEFAULT (1),
    [CreatedAt] datetimeoffset NOT NULL CONSTRAINT [DF_rangos_peso_contenedor_CreatedAt] DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NULL
    , CONSTRAINT [PK_rangos_peso_contenedor] PRIMARY KEY ([Id])
    , CONSTRAINT [CK_rangos_peso_contenedor_Contenedor] CHECK ([Contenedor] IN (20, 40))
    , CONSTRAINT [CK_rangos_peso_contenedor_PesoMaximo] CHECK ([PesoMaximo] > 0)
);

-- Catálogo propio de municipios (Colombia/Venezuela/Ecuador) para el
-- desplegable de Origen/Destino en Captura de Solicitudes.
-- Poblada UNA SOLA VEZ desde tblSAPDANE/tblZonasTarificacionRelacion/
-- tblSAPTarifas(Log) del datacenter corporativo — sin sincronización
-- periódica, con un script de poblado aparte (no por migración de EF Core).
-- CodigoDane no es único por sí solo (choca entre Venezuela y Ecuador) — Id
-- es autoincremental a propósito, la llave natural real es (CodigoDane, Pais).
CREATE TABLE [dbo].[tbl_municipios] (
    [Id] int NOT NULL IDENTITY,
    [CodigoDane] nvarchar(20) NOT NULL,
    [Municipio] nvarchar(150) NOT NULL,
    [Departamento] nvarchar(150) NOT NULL,
    [Pais] nvarchar(2) NOT NULL,
    [NombreTarifasPlaza] nvarchar(60) NULL,
    [ZonaTarificacion] nvarchar(60) NULL
    , CONSTRAINT [PK_tbl_municipios] PRIMARY KEY ([Id])
);

-- Catálogo CRUD propio de bandas de peso (kg) para el formulario de Tarifas de
-- Plaza — reemplaza el número libre del sistema externo. Poblada
-- inicialmente con las bandas de negocio de ../seeder/pesos.csv
-- (no por migración de EF Core). Se administra desde /api/pesos (crear, editar,
-- eliminar y listar).
-- PesoMaximo NULL = banda abierta (PBV +10500).
CREATE TABLE [dbo].[tbl_pesos] (
    [Id] int NOT NULL IDENTITY,
    [PesoMinimo] int NOT NULL,
    [PesoMaximo] int NULL
    , CONSTRAINT [PK_tbl_pesos] PRIMARY KEY ([Id])
);

-- Dimensiones/capacidad físicas reales de un vehículo, para el Plan de Cargue
-- (cubicación 3D): distinto de tbl_configuraciones_vehiculo, que es solo catálogo
-- comercial (tipo/carrocería), no geometría.
CREATE TABLE [dbo].[tbl_vehiculos_cubicacion] (
    [Id] uniqueidentifier NOT NULL,
    [Nombre] nvarchar(100) NOT NULL,
    [Descripcion] nvarchar(300) NULL,
    [LargoInternoMm] decimal(12,2) NOT NULL,
    [AnchoInternoMm] decimal(12,2) NOT NULL,
    [AltoInternoMm] decimal(12,2) NOT NULL,
    [CapacidadKg] decimal(12,2) NOT NULL,
    [TaraKg] decimal(12,2) NOT NULL,
    [PuertaAnchoMm] decimal(12,2) NOT NULL,
    [PuertaAltoMm] decimal(12,2) NOT NULL,
    [PuertaPosicion] nvarchar(20) NOT NULL,
    [EjesJson] nvarchar(max) NOT NULL,
    [ToleranciaParedesMm] decimal(12,2) NOT NULL,
    [ToleranciaEntreUnidadesMm] decimal(12,2) NOT NULL,
    [EsPreset] bit NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_vehiculos_cubicacion] PRIMARY KEY ([Id])
);

-- Proyecciones del catálogo del Cubicador (tipo de mercancía/
-- carrocería), mantenidas por eventos (mercancia.*/carroceria.*). [Id] es el string
-- que asigna el Cubicador, no un uniqueidentifier generado acá — es la llave que
-- viaja como idTipoMercancia por toda la Captura (§3.14 de CONTRATO.md).
CREATE TABLE [dbo].[tbl_tipos_mercancia_catalogo] (
    [Id] nvarchar(64) NOT NULL,
    [CodigoMercancia] nvarchar(40) NOT NULL,
    [NombreMercancia] nvarchar(150) NOT NULL,
    [Categoria] nvarchar(100) NOT NULL,
    [Cubicable] bit NOT NULL,
    [CondicionadaCubicacion] bit NOT NULL,
    [CarroceriaPrincipal] nvarchar(40) NULL,
    [CarroceriaSecundaria] nvarchar(40) NULL,
    [CarroceriaSecundariaCondicionada] bit NOT NULL,
    [ControlAmbientalRequerido] nvarchar(40) NOT NULL,
    [Apilable] bit NOT NULL,
    [Fragil] bit NOT NULL,
    [RotacionLibre] bit NOT NULL,
    [ComentarioCondicion] nvarchar(500) NULL,
    [Activo] bit NOT NULL,
    [Version] int NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_tipos_mercancia_catalogo] PRIMARY KEY ([Id])
);

CREATE TABLE [dbo].[tbl_tipos_carroceria_catalogo] (
    [Id] nvarchar(64) NOT NULL,
    [CodigoCarroceria] nvarchar(40) NOT NULL,
    [NombreCarroceria] nvarchar(150) NOT NULL,
    [Activo] bit NOT NULL,
    [Version] int NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_tipos_carroceria_catalogo] PRIMARY KEY ([Id])
);

-- Servicio adicional facturable (cargue, descargue, ITR, almacenamiento,
-- acompañamiento vehicular, etc.) que se agrega a una cotización; lo mantiene
-- ServiciosLogisticos/AdminTarifas/Admin.
--
-- Reestructurada para unificar en una sola tabla dos categorías
-- con dimensiones de precio distintas: Servicios Logísticos (Almacenamiento por
-- ciudad; ITR por puerto+tipo de máquina+movimiento) y Servicios Adicionales (por
-- ruta, o por origen-destino, según el servicio). Las columnas de dimensión que no
-- le aplican a un servicio llevan 'NO APLICA'.
--
-- Origen/Destino son texto plano (NO FK a tbl_municipios): cuando el nombre
-- del Excel de costos cruza con un municipio real se guarda su nombre
-- canónico (ej. "CARTAGENA DE INDIAS"), y cuando es un peaje/corredor vial sin
-- equivalente (ej. "Peaje De Occidente", "Cali - Yumbo") se guarda tal cual,
-- porque no siempre corresponden a un único municipio.
CREATE TABLE [dbo].[tbl_servicios_conexos] (
    [Id] uniqueidentifier NOT NULL,
    [CodigoServicio] nvarchar(30) NOT NULL,
    [TipoServicio] nvarchar(120) NOT NULL,
    [Categoria] nvarchar(20) NOT NULL DEFAULT (N'logistico'),
    [Origen] nvarchar(150) NOT NULL DEFAULT (N'NO APLICA'),
    [Destino] nvarchar(150) NOT NULL DEFAULT (N'NO APLICA'),
    -- Municipio de Origen y de Destino (tbl_municipios.Id), el mismo id que usan las líneas (S9-HU-15.12).
    -- NULL = sin municipio: el precinto (su ruta es un tipo), un servicio de región (sus zonas SAP
    -- van en tbl_servicios_conexos_zonas) o lo que todavía no se ha ligado.
    [OrigenMunicipioId] int NULL,
    [DestinoMunicipioId] int NULL,
    [Puerto] nvarchar(50) NOT NULL DEFAULT (N'NO APLICA'),
    [Ruta] nvarchar(50) NOT NULL DEFAULT (N'NO APLICA'),
    [TipoMaquina] nvarchar(60) NOT NULL DEFAULT (N'NO APLICA'),
    [Unidad] nvarchar(30) NOT NULL,
    [CostoUnitario] decimal(18,2) NOT NULL,
    -- Precio al cliente, con su margen ya incluido. NULL = el servicio todavía no tiene
    -- precio de venta (la cotización usa el costo). Al final de la tabla, igual que en las bases existentes.
    [PrecioVenta] decimal(18,2) NULL,
    [Vigencia] date NOT NULL,
    [Activo] bit NOT NULL DEFAULT (CONVERT([bit],(1))),
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [ActualizadoPor] uniqueidentifier NULL,
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_servicios_conexos] PRIMARY KEY ([Id])
    , CONSTRAINT [UQ_servicios_conexos_dimensiones] UNIQUE ([CodigoServicio], [Origen], [Destino], [Puerto], [Ruta], [TipoMaquina])
    , CONSTRAINT [CK_servicios_conexos_PrecioVenta] CHECK ([PrecioVenta] IS NULL OR [PrecioVenta] >= 0)
);

-- Zonas SAP donde aplica un servicio de región (S9-HU-15.12, parte 2). Un servicio de región es
-- una sola tarifa, con un precio, que cubre varios municipios: «Eje Cafetero» (ZTC_PEREIRA,
-- ZTC_MANIZALES y ZTC_ARMENIA) o las rutas de acompañamiento que salen de «Cali - Yumbo» (ZTC_CALI).
-- ZonaTarificacion es la misma de tbl_municipios (no es FK porque allí no es única). Un extremo
-- con zonas no lleva municipio en tbl_servicios_conexos (lo valida el backend).
CREATE TABLE [dbo].[tbl_servicios_conexos_zonas] (
    [ServicioConexoId] uniqueidentifier NOT NULL,
    -- 'Origen' o 'Destino': el extremo del servicio que cubre la zona.
    [Extremo] nvarchar(10) NOT NULL,
    [ZonaTarificacion] nvarchar(60) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_servicios_conexos_zonas] PRIMARY KEY ([ServicioConexoId], [Extremo], [ZonaTarificacion])
    , CONSTRAINT [CK_servicios_conexos_zonas_Extremo] CHECK ([Extremo] IN (N'Origen', N'Destino'))
);

-- --- Solicitudes y costeo -------------------------------------------------------
-- El flujo operativo: una solicitud (spot o licitación) del cliente, sus líneas
-- de flete, y el rastro de qué líneas quedaron sin poder costearse solas.

-- Cabecera de una solicitud de flete (spot/licitación), con el score que la
-- prioriza en la bandeja (Comercial, AdminTarifas, ServiciosLogisticos, LiderProceso y Admin).
CREATE TABLE [dbo].[tbl_solicitudes] (
    [Id] uniqueidentifier NOT NULL,
    [ClienteId] uniqueidentifier NOT NULL,
    [Tipo] nvarchar(20) NOT NULL,
    [Modalidad] nvarchar(30) NULL,
    [CondicionesServicio] nvarchar(max) NULL,
    [Deadline] datetimeoffset NULL,
    [ProbabilidadCierre] decimal(9,4) NULL,
    [ValorEstimado] decimal(18,2) NULL,
    [ScorePrioridad] decimal(6,2) NOT NULL DEFAULT ((0.0)),
    [Estado] nvarchar(20) NOT NULL DEFAULT (N'Pendiente'), -- Pendiente, EnCosteo, Autocosteada (NEXO costeó solo todas las líneas), Entregada o Descartada
    [AutocosteadaAt] datetimeoffset NULL, -- Última vez que la solicitud quedó Autocosteada; la usa el Tablero para el cumplimiento a tiempo (S9-HU-23.3)
    [CreadoPor] uniqueidentifier NOT NULL,
    [NombreComercial] nvarchar(200) NULL, -- Nombre del comercial que pidió la solicitud, tal como estaba al crearla: lo envía Cotifly o, si no viene, el del usuario autenticado (S9-HU-20.9)
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [RowVersion] timestamp NULL
    , CONSTRAINT [PK_solicitudes] PRIMARY KEY ([Id])
);

-- Cada tramo/línea de carga dentro de una solicitud: ruta, vehículo, peso,
-- dimensiones — la unidad real que se termina costeando o cargando.
CREATE TABLE [dbo].[tbl_lineas_solicitud] (
    [Id] uniqueidentifier NOT NULL,
    [SolicitudId] uniqueidentifier NOT NULL,
    [NumeroLinea] int NULL, -- Orden de captura dentro de la solicitud
    [RutaId] uniqueidentifier NULL,
    [GrupoRutaId] uniqueidentifier NULL, -- Lo pone Cotifly, agrupa líneas de una misma ruta heterogénea
    [ConfigVehiculoId] uniqueidentifier NULL,
    [Carroceria] nvarchar(100) NULL, -- Carrocería de la línea, tenga o no vehículo (código de tbl_tipos_carroceria_catalogo); en Contenedor siempre PORTACONTENEDORES (S9-HU-19.8)
    [IdRecomendacionVehiculo] nvarchar(64) NULL, -- Recomendación del Cubicador usada para esta línea
    [LineaNegocio] nvarchar(30) NULL,
    [ClaseViaje] nvarchar(20) NULL,
    [Tipologia] nvarchar(30) NULL,
    [Peso] decimal(18,2) NULL,
    [Dimensiones] nvarchar(max) NULL,
    [ValorMercancia] decimal(18,2) NULL,
    [Exclusivo] bit NOT NULL DEFAULT (CONVERT([bit],(0))),
    [Consolidado] bit NOT NULL DEFAULT (CONVERT([bit],(0))),
    [ClaseContenedor] nvarchar(20) NULL,
    [CiudadLevanteContenedor] nvarchar(150) NULL,
    [CiudadLevanteMunicipioId] int NULL, -- Municipio del catálogo de la ciudad de levante (el costeo usa su DANE)
    [LevanteContenedorDiferente] bit NOT NULL DEFAULT (CONVERT([bit],(0))),
    [CiudadDevolucionContenedor] nvarchar(150) NULL,
    [CiudadDevolucionMunicipioId] int NULL, -- Municipio del catálogo de la ciudad de devolución
    [RetornaContenedor] bit NOT NULL DEFAULT (CONVERT([bit],(0))),
    [ValorAprovisionamiento] decimal(18,2) NULL,
    [HorasCargue] decimal(6,2) NULL, -- Horas efectivas de ESTA línea, resueltas al capturar
    [HorasDescargue] decimal(6,2) NULL,
    [EstadoLinea] nvarchar(20) NOT NULL DEFAULT (N'PorCostear'),
    [MotivoPendiente] nvarchar(500) NULL,
    [MotivoRechazo] nvarchar(500) NULL, -- Rechazo de línea en la Mesa de Costeo
    [RechazadaPor] uniqueidentifier NULL,
    [RechazadaAt] datetimeoffset NULL,
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_lineas_solicitud] PRIMARY KEY ([Id])
);

-- Líneas que la carga automática desde Excel NO pudo costear sola (falta de
-- tarifa, dato técnico, etc.), con el motivo — para que alguien las resuelva
-- a mano. Un solo sitio para el motivo: dos sitios contando lo mismo acaban
-- contradiciéndose.
CREATE TABLE [dbo].[tbl_lineas_pendientes_de_costeo] (
    [Id] uniqueidentifier NOT NULL,
    [TrabajoId] uniqueidentifier NOT NULL,
    [SolicitudId] uniqueidentifier NOT NULL,
    [LineaSolicitudId] uniqueidentifier NOT NULL,
    [Tipo] nvarchar(20) NOT NULL,
    [Motivo] nvarchar(500) NOT NULL,
    [ResueltaEn] datetimeoffset NULL,
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_lineas_pendientes_de_costeo] PRIMARY KEY ([Id])
);

-- Estado de la SAGA (MassTransit) del auto-costeo de un Excel capturado: cuántas
-- líneas se resolvieron solas, cuántas quedaron pendientes y por qué. Vive
-- aquí y no en otra base porque ES la respuesta al cliente que pregunta por
-- su trabajo: un reinicio no puede borrarla.
CREATE TABLE [dbo].[tbl_trabajos_auto_costeo] (
    [CorrelationId] uniqueidentifier NOT NULL,
    [Version] int NOT NULL,
    [CurrentState] nvarchar(64) NOT NULL,
    [SolicitudId] uniqueidentifier NOT NULL,
    [SolicitadoPor] uniqueidentifier NOT NULL,
    [SolicitadoEn] datetimeoffset NOT NULL,
    [TerminadoEn] datetimeoffset NULL,
    [TotalLineas] int NULL,
    [Resueltas] int NOT NULL,
    [PendientesTecnicas] int NOT NULL,
    [RequierenManual] int NOT NULL,
    [TokenExpiracion] uniqueidentifier NULL,
    [Secuencia] int NOT NULL DEFAULT ((0))
    , CONSTRAINT [PK_trabajos_auto_costeo] PRIMARY KEY ([CorrelationId])
);

-- --- Cotizaciones ----------------------------------------------------------------
-- Lo que se le entrega al comercial: el precio del flete por solicitud, línea
-- por línea, con sus servicios conexos.

-- Cabecera de la cotización de una solicitud: estado (Borrador→Entregada),
-- resultado (ganada/perdida) y total.
CREATE TABLE [dbo].[tbl_cotizaciones] (
    [Id] uniqueidentifier NOT NULL,
    [SolicitudId] uniqueidentifier NOT NULL,
    [Estado] nvarchar(20) NOT NULL DEFAULT (N'Borrador'),
    [Resultado] nvarchar(20) NOT NULL DEFAULT (N'SinDefinir'),
    [Total] decimal(18,2) NOT NULL DEFAULT ((0.0)),
    [EsAutoCosteo] bit NOT NULL CONSTRAINT [DF_cotizaciones_EsAutoCosteo] DEFAULT ((0)), -- Auto-costeada nunca pasa por /entregar
    [EntregadaPor] uniqueidentifier NULL,
    [EntregadaAt] datetimeoffset NULL,
    [ModificadaTrasEntregaAt] datetimeoffset NULL, -- Último cambio de conexos tras entregar; NO mueve Estado ni EntregadaAt (SLA/métricas)
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [RowVersion] timestamp NULL
    , CONSTRAINT [PK_cotizaciones] PRIMARY KEY ([Id])
);

-- Valor del flete cotizado para una línea de solicitud puntual, y de dónde
-- salió ese valor (Fuente: SAP/SICE-TAC/histórico/manual).
CREATE TABLE [dbo].[tbl_cotizacion_lineas] (
    [Id] uniqueidentifier NOT NULL,
    [CotizacionId] uniqueidentifier NOT NULL,
    [LineaSolicitudId] uniqueidentifier NULL,
    [ValorFlete] decimal(18,2) NOT NULL,
    [ValorAprovisionamiento] decimal(18,2) NULL,
    [ValorRetornoContenedor] decimal(18,2) NULL,
    [Fuente] nvarchar(20) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_cotizacion_lineas] PRIMARY KEY ([Id])
);

-- Servicio conexo aplicado a una cotización, con la cantidad y el valor que
-- realmente se cobró (puede diferir del costo y del precio de venta del catálogo).
CREATE TABLE [dbo].[tbl_cotizacion_conexos] (
    [Id] uniqueidentifier NOT NULL,
    [CotizacionId] uniqueidentifier NOT NULL,
    [CotizacionLineaId] uniqueidentifier NOT NULL, -- Conexo ligado a UNA línea, ya no "general"
    [ServicioConexoId] uniqueidentifier NULL,
    -- 'individual' | 'general' — trazabilidad de si el usuario lo agregó a
    -- esta línea puntual o pidió agregarlo a todas las líneas de una sola vez (que de
    -- todas formas crea una fila por línea, cada una CON su CotizacionLineaId).
    [Origen] nvarchar(20) NOT NULL CONSTRAINT [DF_cotizacion_conexos_Origen] DEFAULT (N'individual'),
    [Cantidad] decimal(12,2) NOT NULL,
    [ValorAplicado] decimal(18,2) NOT NULL,
    -- Precio de venta del servicio al agregarlo (queda fijo); si el servicio no tenía, el
    -- costo. Lo que se cotiza es PrecioVentaUnitario × Cantidad; ValorAplicado sigue siendo el costo.
    [PrecioVentaUnitario] decimal(18,2) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_cotizacion_conexos] PRIMARY KEY ([Id])
    , CONSTRAINT [CK_cotizacion_conexos_PrecioVentaUnitario] CHECK ([PrecioVentaUnitario] >= 0)
);

-- --- Biblioteca de tarifas ---------------------------------------------------------
-- Las fuentes de precio que alimentan la propuesta de tarifa: piso SICE-TAC
-- oficial, histórico de lo realmente cobrado, y ajustes/reglas manuales.

-- Piso SICE-TAC: se resuelve en vivo contra DWSice, no hay tabla
-- local. La caché manual que existía aquí (tbl_tarifas_sicetac, import Excel)
-- se retiró: sin evidencia de uso real y nunca cubría el período vigente.

-- Lo que REALMENTE se cobró en tbl_cotizaciones pasadas (Tarifas Ganadas), para
-- proponer tarifa por precedente cuando SAP/SICE-TAC no alcanzan.
CREATE TABLE [dbo].[tbl_tarifas_historicas] (
    [Id] uniqueidentifier NOT NULL,
    [RutaId] uniqueidentifier NULL,
    [ConfigVehiculoId] uniqueidentifier NULL,
    [CotizacionId] uniqueidentifier NULL,
    [Tipologia] nvarchar(30) NULL,
    [Valor] decimal(18,2) NOT NULL,
    [Fecha] date NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_tarifas_historicas] PRIMARY KEY ([Id])
);

-- Ruta+vehículo donde SOLO aplica SICE-TAC (se excluye la plaza SAP de la
-- propuesta) — decisión manual de AdminTarifas/Admin, única por combinación.
CREATE TABLE [dbo].[tbl_reglas_solo_sicetac] (
    [Id] uniqueidentifier NOT NULL,
    [Origen] nvarchar(150) NOT NULL,
    [Destino] nvarchar(150) NOT NULL,
    [TipoVehiculo] nvarchar(40) NOT NULL,
    [CreadoPor] uniqueidentifier NULL,
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_reglas_solo_sicetac] PRIMARY KEY ([Id])
);

-- Corrección manual de la vigencia de una tarifa de plaza SAP puntual (única
-- por TarifaPlazaId), con quién y por qué la ajustó.
CREATE TABLE [dbo].[tbl_ajustes_vigencia_plaza] (
    [Id] uniqueidentifier NOT NULL,
    [TarifaPlazaId] int NOT NULL,
    [VigenciaOriginal] datetime2 NULL,
    [VigenciaAjustada] datetime2 NOT NULL,
    [Motivo] nvarchar(300) NULL,
    [AjustadoPor] uniqueidentifier NULL,
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_ajustes_vigencia_plaza] PRIMARY KEY ([Id])
);

-- Tarifa de plaza gobernada por Nexo — recrea el formulario de
-- captura que hoy vive en un sistema externo; NO es una copia de solo lectura
-- de tblSAPTarifas.
--
-- Origen/Destino referencian el catálogo propio de municipios
-- (tbl_municipios). RangoPeso (PesoId, catálogo tbl_pesos) y TipoVehiculo
-- (código "2S2"/"3S3"/"C2", igual que clsConfiguracionVehiculo.TipoVehiculo)
-- son dos dimensiones alternativas — contenedor por peso vs. tarifa nacional
-- por tipo de vehículo (Turbo/Sencillo/Mini Mula/Mula) — una tarifa real usa
-- solo una de las dos, por eso ambas son NULLABLE.
--
-- LineaNegocio/ClaseViaje/ClaseContenedor guardan el NOMBRE completo (no el
-- ID) de su catálogo externo (tblSAPLineaNegocio/tblSAPClaseViaje/
-- tblSAPClaseContenedor, dbSolucionesTI): ese ID no significa nada dentro de
-- Nexo (otra base de datos, otro servidor, sin FK real posible), así que el
-- nombre deja la fila legible sin consultar el catálogo externo.
-- ClaseContenedor es NULL cuando la tarifa no es de contenedor (ej. carga
-- suelta nacional).
--
-- Carroceria es opcional (S9-HU-19.8): una tarifa sin carrocería aplica a
-- cualquier carrocería; una con carrocería, solo a las líneas que la tienen.
--
-- Única por sus 8 dimensiones (línea de negocio + clase de viaje + origen +
-- destino + clase de contenedor + rango de peso + tipo de vehículo +
-- carrocería);
-- Valor/Vigencia/DetallesTarifa es lo que cambia con el tiempo para una misma
-- combinación — ver tbl_tarifas_plaza_historico, que guarda cada valor
-- anterior.
CREATE TABLE [dbo].[tbl_tarifas_plaza] (
    [Id] uniqueidentifier NOT NULL,
    [LineaNegocio] nvarchar(100) NOT NULL,
    [ClaseViaje] nvarchar(50) NOT NULL,
    [OrigenMunicipioId] int NOT NULL,
    [DestinoMunicipioId] int NOT NULL,
    [ClaseContenedor] nvarchar(50) NULL,
    [PesoId] int NULL,
    [TipoVehiculo] nvarchar(40) NULL,
    [Carroceria] nvarchar(100) NULL, -- Código de tbl_tipos_carroceria_catalogo (ej. FURGON); NULL = aplica a cualquier carrocería
    [Valor] decimal(18,2) NOT NULL,
    [Vigencia] date NOT NULL,
    [DetallesTarifa] nvarchar(2000) NOT NULL,
    [CreadoPor] uniqueidentifier NULL,
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_tarifas_plaza] PRIMARY KEY ([Id])
    , CONSTRAINT [UQ_tarifas_plaza_dimensiones] UNIQUE ([LineaNegocio], [ClaseViaje], [OrigenMunicipioId], [DestinoMunicipioId], [ClaseContenedor], [PesoId], [TipoVehiculo], [Carroceria])
);

-- Snapshot del valor ANTERIOR de una tarifa de plaza, cada vez que se
-- actualiza una fila de tbl_tarifas_plaza — igual que tblSAPTarifasLog es al
-- tblSAPTarifas del sistema externo. La llena sola el trigger
-- TRG_tarifas_plaza_historico (sección 4, TRIGGERS) — no se escribe a mano.
CREATE TABLE [dbo].[tbl_tarifas_plaza_historico] (
    [Id] uniqueidentifier NOT NULL,
    [TarifaPlazaId] uniqueidentifier NOT NULL,
    [LineaNegocio] nvarchar(100) NOT NULL,
    [ClaseViaje] nvarchar(50) NOT NULL,
    [OrigenMunicipioId] int NOT NULL,
    [DestinoMunicipioId] int NOT NULL,
    [ClaseContenedor] nvarchar(50) NULL,
    [PesoId] int NULL,
    [TipoVehiculo] nvarchar(40) NULL,
    [Carroceria] nvarchar(100) NULL,
    [Valor] decimal(18,2) NOT NULL,
    [Vigencia] date NOT NULL,
    [DetallesTarifa] nvarchar(2000) NOT NULL,
    [CreadoPor] uniqueidentifier NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [ReemplazadoAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_tarifas_plaza_historico] PRIMARY KEY ([Id])
);

-- --- Priorización ------------------------------------------------------------------
-- Qué tan urgente es cada solicitud y con qué pesos se calcula ese puntaje.

-- Estado de la SAGA (MassTransit) que rearma el score de una solicitud cada
-- vez que cambian sus datos o pasa el reloj — el reloj vive en el broker, no
-- en el proceso del API, así que escalar a más réplicas no lo duplica.
CREATE TABLE [dbo].[tbl_cadena_priorizacion] (
    [CorrelationId] uniqueidentifier NOT NULL,
    [Version] int NOT NULL,
    [CurrentState] nvarchar(64) NOT NULL,
    [TokenTic] uniqueidentifier NULL,
    [ArmadaEn] datetimeoffset NOT NULL,
    [RearmadaEn] datetimeoffset NOT NULL,
    [UltimoRecalculoEn] datetimeoffset NULL,
    [RecalculosPorReloj] int NOT NULL,
    [RecalculosPorParametros] int NOT NULL
    , CONSTRAINT [PK_cadena_priorizacion] PRIMARY KEY ([CorrelationId])
);

-- Pesos y constantes de la fórmula del score (urgencia/valor/probabilidad/
-- tipo) — fila única de configuración, editable solo por Admin.
CREATE TABLE [dbo].[tbl_parametros_score] (
    [Id] int IDENTITY(1,1) NOT NULL,
    [PesoUrgencia] float NOT NULL,
    [PesoValor] float NOT NULL,
    [PesoProbabilidad] float NOT NULL,
    [PesoTipo] float NOT NULL,
    [HorizonteHoras] float NOT NULL,
    [ValorReferencia] decimal(18,2) NOT NULL,
    [PuntajeLicitacion] float NOT NULL,
    [PuntajeSpot] float NOT NULL,
    [ValorPorDefectoSinValor] float NOT NULL,
    [ProbabilidadPorDefecto] float NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [RowVersion] timestamp NULL
    , CONSTRAINT [PK_parametros_score] PRIMARY KEY ([Id])
);

-- --- Plan de cargue / cubicación 3D -------------------------------------------------
-- El resultado de la optimización de cargue: qué plan, qué ítems entraron y
-- dónde quedó colocado cada uno dentro del vehículo.

-- Un plan de cargue optimizado para un vehículo: estrategia usada, algoritmo,
-- utilización lograda y las incidencias encontradas.
CREATE TABLE [dbo].[tbl_planes_cargue] (
    [Id] uniqueidentifier NOT NULL,
    [LineaSolicitudId] uniqueidentifier NULL,
    [NumeroVehiculo] int NOT NULL DEFAULT ((0)),
    [VehiculoId] uniqueidentifier NOT NULL,
    [Nombre] nvarchar(150) NOT NULL,
    [Estado] nvarchar(20) NOT NULL,
    [Estrategia] nvarchar(40) NOT NULL,
    [Algoritmo] nvarchar(10) NOT NULL,
    [Semilla] int NULL,
    [PonderacionesJson] nvarchar(max) NULL,
    [PesoTotalKg] decimal(12,2) NOT NULL,
    [VolumenUtilizadoM3] decimal(12,3) NOT NULL,
    [UtilizacionVolumen] decimal(6,2) NOT NULL,
    [UtilizacionPiso] decimal(6,2) NOT NULL,
    [Puntaje] decimal(6,2) NOT NULL,
    [MetricasJson] nvarchar(max) NULL,
    [IncidenciasJson] nvarchar(max) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_planes_cargue] PRIMARY KEY ([Id])
);

-- Por qué el Cubicador rechazó "crear plan desde línea" para una línea. Una fila por línea
-- (la clave es la línea): un rechazo nuevo reemplaza al anterior y pedir el plan otra vez la borra.
CREATE TABLE [dbo].[tbl_rechazos_cubicacion_linea] (
    [LineaSolicitudId] uniqueidentifier NOT NULL,
    [Codigo] nvarchar(60) NOT NULL,
    [Mensaje] nvarchar(1000) NOT NULL,
    [RechazadoAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_rechazos_cubicacion_linea] PRIMARY KEY ([LineaSolicitudId])
);

-- Mercancía a cargar dentro de un plan: dimensiones, peso, y reglas físicas
-- (apilable, frágil, peligroso, refrigerado) que el algoritmo debe respetar.
CREATE TABLE [dbo].[tbl_items_plan_cargue] (
    [Id] uniqueidentifier NOT NULL,
    [PlanCargueId] uniqueidentifier NOT NULL,
    [Sku] nvarchar(60) NOT NULL,
    [Descripcion] nvarchar(200) NOT NULL,
    [Pedido] nvarchar(60) NULL,
    [Cliente] nvarchar(120) NULL,
    [Destino] nvarchar(120) NULL,
    [SecuenciaEntrega] int NOT NULL,
    [LargoMm] decimal(12,2) NOT NULL,
    [AnchoMm] decimal(12,2) NOT NULL,
    [AltoMm] decimal(12,2) NOT NULL,
    [PesoKg] decimal(12,2) NOT NULL,
    [Cantidad] int NOT NULL,
    [Color] nvarchar(9) NULL,
    [Prioridad] int NOT NULL,
    [TipoEmbalaje] nvarchar(40) NULL,
    [Apilable] bit NOT NULL,
    [MaxNiveles] int NOT NULL,
    [MaxPesoEncimaKg] decimal(12,2) NOT NULL,
    [Rotable] bit NOT NULL,
    [MantenerVertical] bit NOT NULL,
    [Fragil] bit NOT NULL,
    [Peligroso] bit NOT NULL,
    [Refrigerado] bit NOT NULL,
    [GrupoCompatibilidad] nvarchar(40) NULL,
    [Observaciones] nvarchar(300) NULL,
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_items_plan_cargue] PRIMARY KEY ([Id])
);

-- Dónde quedó colocada (X/Y/Z, orientación, secuencia) cada unidad de un ítem
-- dentro del vehículo, y si el algoritmo la rechazó y por qué.
CREATE TABLE [dbo].[tbl_colocaciones_cargue] (
    [Id] uniqueidentifier NOT NULL,
    [PlanCargueId] uniqueidentifier NOT NULL,
    [ItemPlanCargueId] uniqueidentifier NOT NULL,
    [IndiceUnidad] int NOT NULL,
    [Cargada] bit NOT NULL,
    [X] decimal(12,2) NOT NULL,
    [Y] decimal(12,2) NOT NULL,
    [Z] decimal(12,2) NOT NULL,
    [LargoColocadoMm] decimal(12,2) NOT NULL,
    [AnchoColocadoMm] decimal(12,2) NOT NULL,
    [AltoColocadoMm] decimal(12,2) NOT NULL,
    [OrientacionIndice] int NOT NULL,
    [SecuenciaCargue] int NOT NULL,
    [SoporteColocacionId] uniqueidentifier NULL,
    [PorcentajeSoporte] decimal(12,2) NOT NULL,
    [PesoEncimaKg] decimal(12,2) NOT NULL,
    [EstadoEstabilidad] nvarchar(20) NOT NULL,
    [Accesibilidad] nvarchar(30) NOT NULL,
    [Bloqueada] bit NOT NULL,
    [AjusteManual] bit NOT NULL,
    [CodigoRechazo] nvarchar(30) NULL,
    [RazonRechazo] nvarchar(500) NULL,
    [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_colocaciones_cargue] PRIMARY KEY ([Id])
);

-- --- Auditoría -----------------------------------------------------------------------

-- Rastro de quién cambió qué (entidad + diff) y cuándo, para trazabilidad.
CREATE TABLE [dbo].[tbl_audit_log] (
    [Id] uniqueidentifier NOT NULL,
    [UsuarioId] uniqueidentifier NULL,
    [Entidad] nvarchar(100) NULL,
    [EntidadId] uniqueidentifier NULL,
    [Accion] nvarchar(50) NULL,
    [Diff] nvarchar(max) NULL,
    [CreatedAt] datetimeoffset NOT NULL
    , CONSTRAINT [PK_audit_log] PRIMARY KEY ([Id])
);

-- Una fila por cada llamada a un modelo de lenguaje (Claude), con éxito o con error: función, usuario, modelo, tokens,
-- costo estimado al momento de la llamada, latencia y resultado. Sirve para el gasto por función y por mes, para el tope
-- por usuario y por día, y para auditar. NO guarda el contenido enviado ni la respuesta (regla de seguridad de la IA).
CREATE TABLE [dbo].[tbl_ia_uso] (
    [Id] uniqueidentifier NOT NULL,
    [Funcion] nvarchar(40) NOT NULL,
    [UsuarioId] uniqueidentifier NULL,
    [Modelo] nvarchar(80) NOT NULL,
    [TokensEntrada] int NOT NULL CONSTRAINT [DF_ia_uso_TokensEntrada] DEFAULT (0),
    [TokensSalida] int NOT NULL CONSTRAINT [DF_ia_uso_TokensSalida] DEFAULT (0),
    [TokensCacheLectura] int NOT NULL CONSTRAINT [DF_ia_uso_TokensCacheLectura] DEFAULT (0),
    [TokensCacheEscritura] int NOT NULL CONSTRAINT [DF_ia_uso_TokensCacheEscritura] DEFAULT (0),
    [CostoEstimadoUsd] decimal(12, 6) NULL,
    [LatenciaMs] int NOT NULL CONSTRAINT [DF_ia_uso_LatenciaMs] DEFAULT (0),
    [Resultado] nvarchar(40) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL CONSTRAINT [DF_ia_uso_CreatedAt] DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_ia_uso] PRIMARY KEY ([Id])
    , CONSTRAINT [CK_ia_uso_cifras_no_negativas] CHECK (
        [TokensEntrada] >= 0 AND [TokensSalida] >= 0 AND [TokensCacheLectura] >= 0 AND [TokensCacheEscritura] >= 0
        AND [LatenciaMs] >= 0 AND ([CostoEstimadoUsd] IS NULL OR [CostoEstimadoUsd] >= 0))
);

-- Conversaciones del asistente de cotización (una por conversación, de quien la inicia), sus mensajes en orden y una fila por cada
-- herramienta que el asistente usó (entrada, salida, fuente y resultado: la prueba de dónde salió cada valor mostrado).
CREATE TABLE [dbo].[tbl_asistente_conversaciones] (
    [Id] uniqueidentifier NOT NULL,
    [UsuarioId] uniqueidentifier NOT NULL,
    [Titulo] nvarchar(120) NOT NULL,
    [Turnos] int NOT NULL CONSTRAINT [DF_asistente_conversaciones_Turnos] DEFAULT (0),
    [CreatedAt] datetimeoffset NOT NULL CONSTRAINT [DF_asistente_conversaciones_CreatedAt] DEFAULT (sysdatetimeoffset()),
    [UpdatedAt] datetimeoffset NOT NULL CONSTRAINT [DF_asistente_conversaciones_UpdatedAt] DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_asistente_conversaciones] PRIMARY KEY ([Id])
    , CONSTRAINT [CK_asistente_conversaciones_turnos] CHECK ([Turnos] >= 0)
);

CREATE TABLE [dbo].[tbl_asistente_mensajes] (
    [Id] uniqueidentifier NOT NULL,
    [ConversacionId] uniqueidentifier NOT NULL,
    [Orden] int NOT NULL,
    [Rol] nvarchar(10) NOT NULL,
    [Contenido] nvarchar(max) NOT NULL CONSTRAINT [DF_asistente_mensajes_Contenido] DEFAULT (N''),
    [Estado] nvarchar(20) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL CONSTRAINT [DF_asistente_mensajes_CreatedAt] DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_asistente_mensajes] PRIMARY KEY ([Id])
    , CONSTRAINT [CK_asistente_mensajes_rol] CHECK ([Rol] IN (N'user', N'assistant'))
    , CONSTRAINT [CK_asistente_mensajes_estado] CHECK ([Estado] IN (N'en_curso', N'completo', N'incompleto', N'descartado'))
);

CREATE TABLE [dbo].[tbl_asistente_herramientas_uso] (
    [Id] uniqueidentifier NOT NULL,
    [ConversacionId] uniqueidentifier NOT NULL,
    [MensajeId] uniqueidentifier NOT NULL,
    [Herramienta] nvarchar(60) NOT NULL,
    [Entrada] nvarchar(max) NOT NULL,
    [Salida] nvarchar(max) NULL,
    [Encontrado] bit NULL,
    [Fuente] nvarchar(200) NULL,
    [Resultado] nvarchar(40) NOT NULL,
    [LatenciaMs] int NOT NULL CONSTRAINT [DF_asistente_herramientas_uso_LatenciaMs] DEFAULT (0),
    [CreatedAt] datetimeoffset NOT NULL CONSTRAINT [DF_asistente_herramientas_uso_CreatedAt] DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_asistente_herramientas_uso] PRIMARY KEY ([Id])
    , CONSTRAINT [CK_asistente_herramientas_uso_entrada_json] CHECK (ISJSON([Entrada]) = 1)
    , CONSTRAINT [CK_asistente_herramientas_uso_salida_json] CHECK ([Salida] IS NULL OR ISJSON([Salida]) = 1)
);

-- Cambios que el asistente propone y la persona confirma (o cancela): agregar o editar un flete, agregar conexos, rechazar una línea o
-- cambiar el vehículo. El asistente nunca escribe; cada fila es también la auditoría de la escritura (quién, cuándo, qué y cómo terminó).
CREATE TABLE [dbo].[tbl_asistente_acciones] (
    [Id] uniqueidentifier NOT NULL,
    [ConversacionId] uniqueidentifier NOT NULL,
    [MensajeId] uniqueidentifier NOT NULL,
    [UsuarioId] uniqueidentifier NOT NULL,
    [Tipo] nvarchar(40) NOT NULL,
    [Parametros] nvarchar(max) NOT NULL,
    [Resumen] nvarchar(500) NOT NULL,
    [Estado] nvarchar(20) NOT NULL CONSTRAINT [DF_asistente_acciones_Estado] DEFAULT (N'pendiente'),
    [VenceAt] datetimeoffset NOT NULL,
    [ResueltaAt] datetimeoffset NULL,
    [ResultadoCodigo] nvarchar(60) NULL,
    [ResultadoMensaje] nvarchar(500) NULL,
    [CreatedAt] datetimeoffset NOT NULL CONSTRAINT [DF_asistente_acciones_CreatedAt] DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_asistente_acciones] PRIMARY KEY ([Id])
    , CONSTRAINT [CK_asistente_acciones_tipo] CHECK ([Tipo] IN (N'agregar_flete', N'editar_flete', N'agregar_conexos', N'rechazar_linea', N'cambiar_vehiculo', N'guardar_preferencia'))
    , CONSTRAINT [CK_asistente_acciones_estado] CHECK ([Estado] IN (N'pendiente', N'ejecutando', N'ejecutada', N'fallida', N'cancelada', N'vencida'))
    , CONSTRAINT [CK_asistente_acciones_parametros_json] CHECK (ISJSON([Parametros]) = 1)
);

-- Reglas y preferencias propias de cada persona para el asistente de cotización (es de quien la guarda; el asistente la recibe al
-- inicio de sus conversaciones y nunca reemplaza las reglas del sistema).
CREATE TABLE [dbo].[tbl_asistente_preferencias] (
    [Id] uniqueidentifier NOT NULL,
    [UsuarioId] uniqueidentifier NOT NULL,
    [ConversacionId] uniqueidentifier NULL,
    [Texto] nvarchar(300) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL CONSTRAINT [DF_asistente_preferencias_CreatedAt] DEFAULT (sysdatetimeoffset())
    , CONSTRAINT [PK_asistente_preferencias] PRIMARY KEY ([Id])
    , CONSTRAINT [CK_asistente_preferencias_texto] CHECK (LEN(LTRIM(RTRIM([Texto]))) >= 5)
);

-- --- Mensajería (MassTransit — Transactional Outbox/Inbox) ---------------------------
-- Viven en ESTA base a propósito: la garantía de atomicidad depende de que el
-- mensaje y los datos del caso de uso se guarden en la misma transacción.

-- Deduplicación de mensajes entrantes por consumidor (evita procesar dos veces
-- el mismo mensaje si el broker lo reentrega).
CREATE TABLE [dbo].[InboxState] (
    [Id] bigint IDENTITY(1,1) NOT NULL,
    [MessageId] uniqueidentifier NOT NULL,
    [ConsumerId] uniqueidentifier NOT NULL,
    [LockId] uniqueidentifier NOT NULL,
    [RowVersion] timestamp NULL,
    [Received] datetime2 NOT NULL,
    [ReceiveCount] int NOT NULL,
    [ExpirationTime] datetime2 NULL,
    [Consumed] datetime2 NULL,
    [Delivered] datetime2 NULL,
    [LastSequenceNumber] bigint NULL
    , CONSTRAINT [PK_InboxState] PRIMARY KEY ([Id])
);

-- Cola transaccional de mensajes salientes: se escriben aquí en la MISMA
-- transacción del caso de uso, y un proceso aparte los publica al broker.
CREATE TABLE [dbo].[OutboxMessage] (
    [SequenceNumber] bigint IDENTITY(1,1) NOT NULL,
    [EnqueueTime] datetime2 NULL,
    [SentTime] datetime2 NOT NULL,
    [Headers] nvarchar(max) NULL,
    [Properties] nvarchar(max) NULL,
    [InboxMessageId] uniqueidentifier NULL,
    [InboxConsumerId] uniqueidentifier NULL,
    [OutboxId] uniqueidentifier NULL,
    [MessageId] uniqueidentifier NOT NULL,
    [ContentType] nvarchar(256) NOT NULL,
    [MessageType] nvarchar(max) NOT NULL,
    [Body] nvarchar(max) NOT NULL,
    [ConversationId] uniqueidentifier NULL,
    [CorrelationId] uniqueidentifier NULL,
    [InitiatorId] uniqueidentifier NULL,
    [RequestId] uniqueidentifier NULL,
    [SourceAddress] nvarchar(256) NULL,
    [DestinationAddress] nvarchar(256) NULL,
    [ResponseAddress] nvarchar(256) NULL,
    [FaultAddress] nvarchar(256) NULL,
    [ExpirationTime] datetime2 NULL
    , CONSTRAINT [PK_OutboxMessage] PRIMARY KEY ([SequenceNumber])
);

-- Un outbox por unidad lógica de trabajo (p. ej. una saga): agrupa y ordena
-- los OutboxMessage que le pertenecen.
CREATE TABLE [dbo].[OutboxState] (
    [OutboxId] uniqueidentifier NOT NULL,
    [LockId] uniqueidentifier NOT NULL,
    [RowVersion] timestamp NULL,
    [Created] datetime2 NOT NULL,
    [Delivered] datetime2 NULL,
    [LastSequenceNumber] bigint NULL
    , CONSTRAINT [PK_OutboxState] PRIMARY KEY ([OutboxId])
);

-- --- Libro de control de EF Core ------------------------------------------------------
-- Tabla heredada de cuando NEXO usaba migraciones de EF Core. Hoy no hay migraciones:
-- el esquema se aplica con este archivo y la aplicación no usa esta tabla. Se conserva
-- vacía por compatibilidad; no se edita a mano.
CREATE TABLE [dbo].[__EFMigrationsHistory] (
    [MigrationId] nvarchar(150) NOT NULL,
    [ProductVersion] nvarchar(32) NOT NULL,
    CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
);

-- =============================================================================
-- 2. ÍNDICES
-- =============================================================================
-- Únicos: reglas de negocio (NIT de cliente, ruta origen+destino, email de
-- usuario, etc.). El resto son de rendimiento, sobre las columnas por las que
-- de verdad se filtra (FKs, bandeja por Estado+ScorePrioridad, etc.).

CREATE UNIQUE INDEX [IX_ajustes_vigencia_plaza_TarifaPlazaId] ON [dbo].[tbl_ajustes_vigencia_plaza] ([TarifaPlazaId]);
CREATE INDEX [IX_audit_log_Entidad_EntidadId] ON [dbo].[tbl_audit_log] ([Entidad], [EntidadId]);
CREATE INDEX [IX_audit_log_UsuarioId] ON [dbo].[tbl_audit_log] ([UsuarioId]);
CREATE UNIQUE INDEX [IX_clientes_Nit] ON [dbo].[tbl_clientes] ([Nit]);
CREATE UNIQUE INDEX [IX_diccionario_cliente_Unico] ON [dbo].[tbl_diccionario_cliente] ([ClienteId], [TerminoNormalizado], [Tipo], [Contexto]);
CREATE INDEX [IX_diccionario_cliente_ClienteId_Tipo] ON [dbo].[tbl_diccionario_cliente] ([ClienteId], [Tipo]);
CREATE UNIQUE INDEX [IX_desgloses_cliente_Texto] ON [dbo].[tbl_desgloses_cliente] ([ClienteId], [Campo], [TextoNormalizado]);
CREATE UNIQUE INDEX [IX_instrucciones_desglose_cliente_Campo] ON [dbo].[tbl_instrucciones_desglose_cliente] ([ClienteId], [Campo]);
CREATE UNIQUE INDEX [IX_mapeo_vehiculo_tarifario_TipoVehiculo] ON [dbo].[tbl_mapeo_vehiculo_tarifario] ([TipoVehiculo]);
CREATE UNIQUE INDEX [IX_plantillas_mapeo_cliente_Firma] ON [dbo].[tbl_plantillas_mapeo_cliente] ([ClienteId], [FirmaEncabezados]);
CREATE INDEX [IX_recetas_lectura_cliente_ClienteId] ON [dbo].[tbl_recetas_lectura_cliente] ([ClienteId]);
CREATE UNIQUE INDEX [IX_rangos_peso_contenedor_Contenedor_TipoVehiculo] ON [dbo].[tbl_rangos_peso_contenedor] ([Contenedor], [TipoVehiculo]);
CREATE INDEX [IX_colocaciones_cargue_ItemPlanCargueId] ON [dbo].[tbl_colocaciones_cargue] ([ItemPlanCargueId]);
CREATE INDEX [IX_colocaciones_cargue_PlanCargueId_Cargada] ON [dbo].[tbl_colocaciones_cargue] ([PlanCargueId], [Cargada]);
CREATE INDEX [IX_cotizacion_conexos_CotizacionId] ON [dbo].[tbl_cotizacion_conexos] ([CotizacionId]);
CREATE INDEX [IX_cotizacion_conexos_ServicioConexoId] ON [dbo].[tbl_cotizacion_conexos] ([ServicioConexoId]);
CREATE INDEX [IX_cotizacion_conexos_CotizacionLineaId] ON [dbo].[tbl_cotizacion_conexos] ([CotizacionLineaId]);
CREATE INDEX [IX_cotizacion_lineas_CotizacionId] ON [dbo].[tbl_cotizacion_lineas] ([CotizacionId]);
CREATE INDEX [IX_cotizacion_lineas_LineaSolicitudId] ON [dbo].[tbl_cotizacion_lineas] ([LineaSolicitudId]);
CREATE UNIQUE INDEX [IX_cotizacion_lineas_Cotizacion_LineaSolicitud] ON [dbo].[tbl_cotizacion_lineas] ([CotizacionId], [LineaSolicitudId]) WHERE ([LineaSolicitudId] IS NOT NULL);
CREATE INDEX [IX_cotizaciones_EntregadaPor] ON [dbo].[tbl_cotizaciones] ([EntregadaPor]);
CREATE INDEX [IX_cotizaciones_SolicitudId] ON [dbo].[tbl_cotizaciones] ([SolicitudId]);
CREATE UNIQUE INDEX [AK_InboxState_MessageId_ConsumerId] ON [dbo].[InboxState] ([MessageId], [ConsumerId]);
CREATE INDEX [IX_ia_uso_Funcion_CreatedAt] ON [dbo].[tbl_ia_uso] ([Funcion], [CreatedAt]) INCLUDE ([Modelo], [TokensEntrada], [TokensSalida], [CostoEstimadoUsd], [Resultado]);
CREATE INDEX [IX_ia_uso_UsuarioId_CreatedAt] ON [dbo].[tbl_ia_uso] ([UsuarioId], [CreatedAt]) INCLUDE ([Funcion], [TokensEntrada], [TokensSalida], [CostoEstimadoUsd]);
CREATE INDEX [IX_asistente_conversaciones_UsuarioId_UpdatedAt] ON [dbo].[tbl_asistente_conversaciones] ([UsuarioId], [UpdatedAt]);
CREATE UNIQUE INDEX [IX_asistente_mensajes_ConversacionId_Orden] ON [dbo].[tbl_asistente_mensajes] ([ConversacionId], [Orden]);
CREATE INDEX [IX_asistente_herramientas_uso_ConversacionId_CreatedAt] ON [dbo].[tbl_asistente_herramientas_uso] ([ConversacionId], [CreatedAt]);
CREATE INDEX [IX_asistente_herramientas_uso_MensajeId] ON [dbo].[tbl_asistente_herramientas_uso] ([MensajeId]);
CREATE INDEX [IX_asistente_acciones_ConversacionId_CreatedAt] ON [dbo].[tbl_asistente_acciones] ([ConversacionId], [CreatedAt]);
CREATE INDEX [IX_asistente_acciones_MensajeId] ON [dbo].[tbl_asistente_acciones] ([MensajeId]);
CREATE INDEX [IX_asistente_preferencias_UsuarioId_CreatedAt] ON [dbo].[tbl_asistente_preferencias] ([UsuarioId], [CreatedAt]);
CREATE INDEX [IX_InboxState_Delivered] ON [dbo].[InboxState] ([Delivered]);
CREATE INDEX [IX_items_plan_cargue_PlanCargueId] ON [dbo].[tbl_items_plan_cargue] ([PlanCargueId]);
-- Filtrado a las pendientes: indexar las ya resueltas no aporta y la tabla crece.
CREATE INDEX [IX_lineas_pendientes_de_costeo_SolicitudId] ON [dbo].[tbl_lineas_pendientes_de_costeo] ([SolicitudId]) WHERE ([ResueltaEn] IS NULL);
CREATE INDEX [IX_lineas_pendientes_de_costeo_TrabajoId_LineaSolicitudId_Tipo] ON [dbo].[tbl_lineas_pendientes_de_costeo] ([TrabajoId], [LineaSolicitudId], [Tipo]);
CREATE INDEX [IX_lineas_solicitud_CiudadDevolucionMunicipioId] ON [dbo].[tbl_lineas_solicitud] ([CiudadDevolucionMunicipioId]);
CREATE INDEX [IX_lineas_solicitud_CiudadLevanteMunicipioId] ON [dbo].[tbl_lineas_solicitud] ([CiudadLevanteMunicipioId]);
CREATE INDEX [IX_lineas_solicitud_ConfigVehiculoId] ON [dbo].[tbl_lineas_solicitud] ([ConfigVehiculoId]);
CREATE INDEX [IX_lineas_solicitud_RutaId] ON [dbo].[tbl_lineas_solicitud] ([RutaId]);
CREATE INDEX [IX_lineas_solicitud_SolicitudId] ON [dbo].[tbl_lineas_solicitud] ([SolicitudId]);
CREATE UNIQUE INDEX [IX_mapeo_rol_portal_IdRolPortal] ON [dbo].[tbl_mapeo_rol_portal] ([IdRolPortal]) WHERE ([IdRolPortal] IS NOT NULL);
-- Llave natural real (el código DANE solo no es único, choca entre Venezuela y Ecuador).
CREATE UNIQUE INDEX [IX_tbl_municipios_CodigoDane_Pais] ON [dbo].[tbl_municipios] ([CodigoDane], [Pais]);
CREATE INDEX [IX_tbl_municipios_NombreTarifasPlaza] ON [dbo].[tbl_municipios] ([NombreTarifasPlaza]);
CREATE INDEX [IX_OutboxMessage_EnqueueTime] ON [dbo].[OutboxMessage] ([EnqueueTime]);
CREATE INDEX [IX_OutboxMessage_ExpirationTime] ON [dbo].[OutboxMessage] ([ExpirationTime]);
CREATE UNIQUE INDEX [IX_OutboxMessage_InboxMessageId_InboxConsumerId_SequenceNumber] ON [dbo].[OutboxMessage] ([InboxMessageId], [InboxConsumerId], [SequenceNumber]) WHERE ([InboxMessageId] IS NOT NULL AND [InboxConsumerId] IS NOT NULL);
CREATE UNIQUE INDEX [IX_OutboxMessage_OutboxId_SequenceNumber] ON [dbo].[OutboxMessage] ([OutboxId], [SequenceNumber]) WHERE ([OutboxId] IS NOT NULL);
CREATE INDEX [IX_OutboxState_Created] ON [dbo].[OutboxState] ([Created]);
CREATE INDEX [IX_planes_cargue_LineaSolicitudId] ON [dbo].[tbl_planes_cargue] ([LineaSolicitudId]);
CREATE INDEX [IX_planes_cargue_VehiculoId] ON [dbo].[tbl_planes_cargue] ([VehiculoId]);
CREATE UNIQUE INDEX [IX_reglas_solo_sicetac_Origen_Destino_TipoVehiculo] ON [dbo].[tbl_reglas_solo_sicetac] ([Origen], [Destino], [TipoVehiculo]);
CREATE UNIQUE INDEX [IX_rutas_Origen_Destino] ON [dbo].[tbl_rutas] ([Origen], [Destino]);
CREATE INDEX [IX_servicios_conexos_ActualizadoPor] ON [dbo].[tbl_servicios_conexos] ([ActualizadoPor]);
CREATE INDEX [IX_servicios_conexos_CodigoServicio] ON [dbo].[tbl_servicios_conexos] ([CodigoServicio]);
CREATE INDEX [IX_servicios_conexos_OrigenMunicipioId] ON [dbo].[tbl_servicios_conexos] ([OrigenMunicipioId]);
CREATE INDEX [IX_servicios_conexos_DestinoMunicipioId] ON [dbo].[tbl_servicios_conexos] ([DestinoMunicipioId]);
CREATE INDEX [IX_servicios_conexos_zonas_ZonaTarificacion] ON [dbo].[tbl_servicios_conexos_zonas] ([ZonaTarificacion]);
CREATE INDEX [IX_solicitudes_ClienteId] ON [dbo].[tbl_solicitudes] ([ClienteId]);
CREATE INDEX [IX_solicitudes_CreadoPor] ON [dbo].[tbl_solicitudes] ([CreadoPor]);
CREATE INDEX [IX_solicitudes_Deadline] ON [dbo].[tbl_solicitudes] ([Deadline]);
-- La consulta real de la bandeja: filtra por estado y ordena por score.
CREATE INDEX [IX_solicitudes_Estado_ScorePrioridad] ON [dbo].[tbl_solicitudes] ([Estado], [ScorePrioridad]);
CREATE INDEX [IX_tarifas_historicas_ConfigVehiculoId] ON [dbo].[tbl_tarifas_historicas] ([ConfigVehiculoId]);
CREATE INDEX [IX_tarifas_historicas_CotizacionId] ON [dbo].[tbl_tarifas_historicas] ([CotizacionId]);
CREATE INDEX [IX_tarifas_historicas_RutaId_ConfigVehiculoId_Tipologia] ON [dbo].[tbl_tarifas_historicas] ([RutaId], [ConfigVehiculoId], [Tipologia]);
CREATE INDEX [IX_tarifas_plaza_OrigenMunicipioId] ON [dbo].[tbl_tarifas_plaza] ([OrigenMunicipioId]);
CREATE INDEX [IX_tarifas_plaza_DestinoMunicipioId] ON [dbo].[tbl_tarifas_plaza] ([DestinoMunicipioId]);
CREATE INDEX [IX_tarifas_plaza_PesoId] ON [dbo].[tbl_tarifas_plaza] ([PesoId]);
CREATE INDEX [IX_tarifas_plaza_historico_TarifaPlazaId] ON [dbo].[tbl_tarifas_plaza_historico] ([TarifaPlazaId]);
CREATE UNIQUE INDEX [IX_usuarios_Email] ON [dbo].[tbl_usuarios] ([Email]);
CREATE UNIQUE INDEX [IX_usuarios_IdentidadPortalId] ON [dbo].[tbl_usuarios] ([IdentidadPortalId]) WHERE ([IdentidadPortalId] IS NOT NULL);

-- =============================================================================
-- 3. LLAVES FORÁNEAS
-- =============================================================================
-- Todas se agregan después de crear las tablas para no depender del orden de
-- creación (hay referencias cruzadas, p. ej. tbl_cotizaciones <-> tbl_tarifas_historicas),
-- y después de los índices porque algunas apuntan a un índice único (ver encabezado).

ALTER TABLE [dbo].[tbl_audit_log] ADD CONSTRAINT [FK_audit_log_usuarios_UsuarioId] FOREIGN KEY ([UsuarioId]) REFERENCES [dbo].[tbl_usuarios] ([Id]);
ALTER TABLE [dbo].[tbl_ia_uso] ADD CONSTRAINT [FK_ia_uso_usuarios_UsuarioId] FOREIGN KEY ([UsuarioId]) REFERENCES [dbo].[tbl_usuarios] ([Id]);
ALTER TABLE [dbo].[tbl_asistente_conversaciones] ADD CONSTRAINT [FK_asistente_conversaciones_usuarios_UsuarioId] FOREIGN KEY ([UsuarioId]) REFERENCES [dbo].[tbl_usuarios] ([Id]);
ALTER TABLE [dbo].[tbl_asistente_mensajes] ADD CONSTRAINT [FK_asistente_mensajes_conversaciones_ConversacionId] FOREIGN KEY ([ConversacionId]) REFERENCES [dbo].[tbl_asistente_conversaciones] ([Id]);
ALTER TABLE [dbo].[tbl_asistente_herramientas_uso] ADD CONSTRAINT [FK_asistente_herramientas_uso_conversaciones_ConversacionId] FOREIGN KEY ([ConversacionId]) REFERENCES [dbo].[tbl_asistente_conversaciones] ([Id]);
ALTER TABLE [dbo].[tbl_asistente_herramientas_uso] ADD CONSTRAINT [FK_asistente_herramientas_uso_mensajes_MensajeId] FOREIGN KEY ([MensajeId]) REFERENCES [dbo].[tbl_asistente_mensajes] ([Id]);
ALTER TABLE [dbo].[tbl_asistente_acciones] ADD CONSTRAINT [FK_asistente_acciones_conversaciones_ConversacionId] FOREIGN KEY ([ConversacionId]) REFERENCES [dbo].[tbl_asistente_conversaciones] ([Id]);
ALTER TABLE [dbo].[tbl_asistente_acciones] ADD CONSTRAINT [FK_asistente_acciones_mensajes_MensajeId] FOREIGN KEY ([MensajeId]) REFERENCES [dbo].[tbl_asistente_mensajes] ([Id]);
ALTER TABLE [dbo].[tbl_asistente_acciones] ADD CONSTRAINT [FK_asistente_acciones_usuarios_UsuarioId] FOREIGN KEY ([UsuarioId]) REFERENCES [dbo].[tbl_usuarios] ([Id]);
ALTER TABLE [dbo].[tbl_asistente_preferencias] ADD CONSTRAINT [FK_asistente_preferencias_usuarios_UsuarioId] FOREIGN KEY ([UsuarioId]) REFERENCES [dbo].[tbl_usuarios] ([Id]);
ALTER TABLE [dbo].[tbl_asistente_preferencias] ADD CONSTRAINT [FK_asistente_preferencias_conversaciones_ConversacionId] FOREIGN KEY ([ConversacionId]) REFERENCES [dbo].[tbl_asistente_conversaciones] ([Id]);
ALTER TABLE [dbo].[tbl_colocaciones_cargue] ADD CONSTRAINT [FK_colocaciones_cargue_items_plan_cargue_ItemPlanCargueId] FOREIGN KEY ([ItemPlanCargueId]) REFERENCES [dbo].[tbl_items_plan_cargue] ([Id]);
ALTER TABLE [dbo].[tbl_colocaciones_cargue] ADD CONSTRAINT [FK_colocaciones_cargue_planes_cargue_PlanCargueId] FOREIGN KEY ([PlanCargueId]) REFERENCES [dbo].[tbl_planes_cargue] ([Id]) ON DELETE CASCADE;
ALTER TABLE [dbo].[tbl_cotizacion_conexos] ADD CONSTRAINT [FK_cotizacion_conexos_cotizaciones_CotizacionId] FOREIGN KEY ([CotizacionId]) REFERENCES [dbo].[tbl_cotizaciones] ([Id]) ON DELETE CASCADE;
ALTER TABLE [dbo].[tbl_cotizacion_conexos] ADD CONSTRAINT [FK_cotizacion_conexos_servicios_conexos_ServicioConexoId] FOREIGN KEY ([ServicioConexoId]) REFERENCES [dbo].[tbl_servicios_conexos] ([Id]);
-- NO CASCADE: clsCotizacion ya cascadea directo hacia Conexos (constraint de arriba) —
-- un segundo camino Cotizacion->Lineas->Conexos en cascada violaría "multiple cascade paths".
ALTER TABLE [dbo].[tbl_cotizacion_conexos] ADD CONSTRAINT [FK_cotizacion_conexos_cotizacion_lineas_CotizacionLineaId] FOREIGN KEY ([CotizacionLineaId]) REFERENCES [dbo].[tbl_cotizacion_lineas] ([Id]);
ALTER TABLE [dbo].[tbl_cotizacion_lineas] ADD CONSTRAINT [FK_cotizacion_lineas_cotizaciones_CotizacionId] FOREIGN KEY ([CotizacionId]) REFERENCES [dbo].[tbl_cotizaciones] ([Id]) ON DELETE CASCADE;
ALTER TABLE [dbo].[tbl_cotizacion_lineas] ADD CONSTRAINT [FK_cotizacion_lineas_lineas_solicitud_LineaSolicitudId] FOREIGN KEY ([LineaSolicitudId]) REFERENCES [dbo].[tbl_lineas_solicitud] ([Id]);
ALTER TABLE [dbo].[tbl_cotizaciones] ADD CONSTRAINT [FK_cotizaciones_solicitudes_SolicitudId] FOREIGN KEY ([SolicitudId]) REFERENCES [dbo].[tbl_solicitudes] ([Id]);
ALTER TABLE [dbo].[tbl_cotizaciones] ADD CONSTRAINT [FK_cotizaciones_usuarios_EntregadaPor] FOREIGN KEY ([EntregadaPor]) REFERENCES [dbo].[tbl_usuarios] ([Id]);
ALTER TABLE [dbo].[tbl_items_plan_cargue] ADD CONSTRAINT [FK_items_plan_cargue_planes_cargue_PlanCargueId] FOREIGN KEY ([PlanCargueId]) REFERENCES [dbo].[tbl_planes_cargue] ([Id]) ON DELETE CASCADE;
ALTER TABLE [dbo].[tbl_rechazos_cubicacion_linea] ADD CONSTRAINT [FK_rechazos_cubicacion_linea_lineas_solicitud_LineaSolicitudId] FOREIGN KEY ([LineaSolicitudId]) REFERENCES [dbo].[tbl_lineas_solicitud] ([Id]) ON DELETE CASCADE;
ALTER TABLE [dbo].[tbl_lineas_solicitud] ADD CONSTRAINT [FK_lineas_solicitud_municipios_CiudadLevanteMunicipioId] FOREIGN KEY ([CiudadLevanteMunicipioId]) REFERENCES [dbo].[tbl_municipios] ([Id]);
ALTER TABLE [dbo].[tbl_lineas_solicitud] ADD CONSTRAINT [FK_lineas_solicitud_municipios_CiudadDevolucionMunicipioId] FOREIGN KEY ([CiudadDevolucionMunicipioId]) REFERENCES [dbo].[tbl_municipios] ([Id]);
ALTER TABLE [dbo].[tbl_lineas_solicitud] ADD CONSTRAINT [FK_lineas_solicitud_configuraciones_vehiculo_ConfigVehiculoId] FOREIGN KEY ([ConfigVehiculoId]) REFERENCES [dbo].[tbl_configuraciones_vehiculo] ([Id]);
ALTER TABLE [dbo].[tbl_lineas_solicitud] ADD CONSTRAINT [FK_lineas_solicitud_rutas_RutaId] FOREIGN KEY ([RutaId]) REFERENCES [dbo].[tbl_rutas] ([Id]);
ALTER TABLE [dbo].[tbl_rutas] ADD CONSTRAINT [FK_rutas_municipios_OrigenMunicipioId] FOREIGN KEY ([OrigenMunicipioId]) REFERENCES [dbo].[tbl_municipios] ([Id]);
ALTER TABLE [dbo].[tbl_rutas] ADD CONSTRAINT [FK_rutas_municipios_DestinoMunicipioId] FOREIGN KEY ([DestinoMunicipioId]) REFERENCES [dbo].[tbl_municipios] ([Id]);
ALTER TABLE [dbo].[tbl_lineas_solicitud] ADD CONSTRAINT [FK_lineas_solicitud_solicitudes_SolicitudId] FOREIGN KEY ([SolicitudId]) REFERENCES [dbo].[tbl_solicitudes] ([Id]) ON DELETE CASCADE;
-- Apunta al índice único AK_InboxState_MessageId_ConsumerId, no a la llave primaria.
ALTER TABLE [dbo].[OutboxMessage] ADD CONSTRAINT [FK_OutboxMessage_InboxState_InboxMessageId_InboxConsumerId] FOREIGN KEY ([InboxMessageId], [InboxConsumerId]) REFERENCES [dbo].[InboxState] ([MessageId], [ConsumerId]);
ALTER TABLE [dbo].[OutboxMessage] ADD CONSTRAINT [FK_OutboxMessage_OutboxState_OutboxId] FOREIGN KEY ([OutboxId]) REFERENCES [dbo].[OutboxState] ([OutboxId]);
ALTER TABLE [dbo].[tbl_planes_cargue] ADD CONSTRAINT [FK_planes_cargue_vehiculos_cubicacion_VehiculoId] FOREIGN KEY ([VehiculoId]) REFERENCES [dbo].[tbl_vehiculos_cubicacion] ([Id]);
ALTER TABLE [dbo].[tbl_servicios_conexos] ADD CONSTRAINT [FK_servicios_conexos_usuarios_ActualizadoPor] FOREIGN KEY ([ActualizadoPor]) REFERENCES [dbo].[tbl_usuarios] ([Id]);
ALTER TABLE [dbo].[tbl_servicios_conexos] ADD CONSTRAINT [FK_servicios_conexos_municipios_OrigenMunicipioId] FOREIGN KEY ([OrigenMunicipioId]) REFERENCES [dbo].[tbl_municipios] ([Id]);
ALTER TABLE [dbo].[tbl_servicios_conexos] ADD CONSTRAINT [FK_servicios_conexos_municipios_DestinoMunicipioId] FOREIGN KEY ([DestinoMunicipioId]) REFERENCES [dbo].[tbl_municipios] ([Id]);
ALTER TABLE [dbo].[tbl_servicios_conexos_zonas] ADD CONSTRAINT [FK_servicios_conexos_zonas_servicios_conexos_ServicioConexoId] FOREIGN KEY ([ServicioConexoId]) REFERENCES [dbo].[tbl_servicios_conexos] ([Id]) ON DELETE CASCADE;
ALTER TABLE [dbo].[tbl_solicitudes] ADD CONSTRAINT [FK_solicitudes_clientes_ClienteId] FOREIGN KEY ([ClienteId]) REFERENCES [dbo].[tbl_clientes] ([Id]);
ALTER TABLE [dbo].[tbl_diccionario_cliente] ADD CONSTRAINT [FK_diccionario_cliente_clientes_ClienteId] FOREIGN KEY ([ClienteId]) REFERENCES [dbo].[tbl_clientes] ([Id]);
ALTER TABLE [dbo].[tbl_desgloses_cliente] ADD CONSTRAINT [FK_desgloses_cliente_clientes_ClienteId] FOREIGN KEY ([ClienteId]) REFERENCES [dbo].[tbl_clientes] ([Id]);
ALTER TABLE [dbo].[tbl_instrucciones_desglose_cliente] ADD CONSTRAINT [FK_instrucciones_desglose_cliente_clientes_ClienteId] FOREIGN KEY ([ClienteId]) REFERENCES [dbo].[tbl_clientes] ([Id]);
ALTER TABLE [dbo].[tbl_plantillas_mapeo_cliente] ADD CONSTRAINT [FK_plantillas_mapeo_cliente_clientes_ClienteId] FOREIGN KEY ([ClienteId]) REFERENCES [dbo].[tbl_clientes] ([Id]);
ALTER TABLE [dbo].[tbl_recetas_lectura_cliente] ADD CONSTRAINT [FK_recetas_lectura_cliente_clientes_ClienteId] FOREIGN KEY ([ClienteId]) REFERENCES [dbo].[tbl_clientes] ([Id]);
-- Apunta al índice único IX_mapeo_vehiculo_tarifario_TipoVehiculo, no a la llave primaria.
ALTER TABLE [dbo].[tbl_rangos_peso_contenedor] ADD CONSTRAINT [FK_rangos_peso_contenedor_mapeo_vehiculo_tarifario_TipoVehiculo] FOREIGN KEY ([TipoVehiculo]) REFERENCES [dbo].[tbl_mapeo_vehiculo_tarifario] ([TipoVehiculo]);
ALTER TABLE [dbo].[tbl_solicitudes] ADD CONSTRAINT [FK_solicitudes_usuarios_CreadoPor] FOREIGN KEY ([CreadoPor]) REFERENCES [dbo].[tbl_usuarios] ([Id]);
ALTER TABLE [dbo].[tbl_tarifas_historicas] ADD CONSTRAINT [FK_tarifas_historicas_configuraciones_vehiculo_ConfigVehiculoId] FOREIGN KEY ([ConfigVehiculoId]) REFERENCES [dbo].[tbl_configuraciones_vehiculo] ([Id]);
ALTER TABLE [dbo].[tbl_tarifas_historicas] ADD CONSTRAINT [FK_tarifas_historicas_cotizaciones_CotizacionId] FOREIGN KEY ([CotizacionId]) REFERENCES [dbo].[tbl_cotizaciones] ([Id]);
ALTER TABLE [dbo].[tbl_tarifas_historicas] ADD CONSTRAINT [FK_tarifas_historicas_rutas_RutaId] FOREIGN KEY ([RutaId]) REFERENCES [dbo].[tbl_rutas] ([Id]);
ALTER TABLE [dbo].[tbl_tarifas_plaza] ADD CONSTRAINT [FK_tarifas_plaza_municipios_OrigenMunicipioId] FOREIGN KEY ([OrigenMunicipioId]) REFERENCES [dbo].[tbl_municipios] ([Id]);
ALTER TABLE [dbo].[tbl_tarifas_plaza] ADD CONSTRAINT [FK_tarifas_plaza_municipios_DestinoMunicipioId] FOREIGN KEY ([DestinoMunicipioId]) REFERENCES [dbo].[tbl_municipios] ([Id]);
ALTER TABLE [dbo].[tbl_tarifas_plaza] ADD CONSTRAINT [FK_tarifas_plaza_pesos_PesoId] FOREIGN KEY ([PesoId]) REFERENCES [dbo].[tbl_pesos] ([Id]);
ALTER TABLE [dbo].[tbl_tarifas_plaza_historico] ADD CONSTRAINT [FK_tarifas_plaza_historico_tarifas_plaza_TarifaPlazaId] FOREIGN KEY ([TarifaPlazaId]) REFERENCES [dbo].[tbl_tarifas_plaza] ([Id]) ON DELETE CASCADE;

-- =============================================================================
-- 4. TRIGGERS
-- =============================================================================

-- Cada vez que se actualiza el Valor, la Vigencia, los DetallesTarifa o la
-- Carroceria de una fila de tbl_tarifas_plaza, archiva el valor ANTERIOR completo
-- (todas sus dimensiones) en tbl_tarifas_plaza_historico antes de perderlo. No
-- dispara en un UPDATE que no toque esas 4 columnas. Soporta actualizar varias
-- filas en una sola sentencia (opera sobre toda la pseudo-tabla "deleted", no
-- fila por fila).
GO
CREATE TRIGGER [dbo].[TRG_tarifas_plaza_historico]
ON [dbo].[tbl_tarifas_plaza]
AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;

    IF NOT (UPDATE(Valor) OR UPDATE(Vigencia) OR UPDATE(DetallesTarifa) OR UPDATE(Carroceria))
        RETURN;

    INSERT INTO [dbo].[tbl_tarifas_plaza_historico] (
        [Id], [TarifaPlazaId], [LineaNegocio], [ClaseViaje], [OrigenMunicipioId],
        [DestinoMunicipioId], [ClaseContenedor], [PesoId], [TipoVehiculo], [Carroceria], [Valor],
        [Vigencia], [DetallesTarifa], [CreadoPor], [CreatedAt], [ReemplazadoAt]
    )
    SELECT
        NEWID(), d.[Id], d.[LineaNegocio], d.[ClaseViaje], d.[OrigenMunicipioId],
        d.[DestinoMunicipioId], d.[ClaseContenedor], d.[PesoId], d.[TipoVehiculo], d.[Carroceria], d.[Valor],
        d.[Vigencia], d.[DetallesTarifa], d.[CreadoPor], d.[CreatedAt], sysdatetimeoffset()
    FROM deleted d;
END;

GO
