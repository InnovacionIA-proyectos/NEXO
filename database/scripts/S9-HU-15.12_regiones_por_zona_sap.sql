/*
  S9-HU-15.12 · Servicios de región por zona SAP · parte 2 (issue #484)

  Un servicio de región es una sola tarifa, con un precio y un costo, que aplica en varios municipios. En la parte 1
  el «Eje Cafetero» quedó como 16 filas con el mismo precio, una por municipio, y en la Biblioteca se veía como 16
  servicios distintos. Aquí se corrige (decisión de Sara, 27-nov-2026): el servicio vuelve a ser una sola fila y
  guarda las zonas SAP (tbl_municipios.ZonaTarificacion) donde aplica.

  Parte A · tabla nueva tbl_servicios_conexos_zonas: qué zonas SAP cubre cada servicio, en su origen o en su
    destino. Un extremo con zonas no lleva municipio (OrigenMunicipioId o DestinoMunicipioId quedan vacíos).
  Parte B · «Eje Cafetero» (almacenamiento) vuelve a ser una sola fila, con origen en las zonas ZTC_PEREIRA,
    ZTC_MANIZALES y ZTC_ARMENIA, que tienen justo sus 16 municipios. Se borran las 15 copias de la parte 1. Si
    alguna cotización ya usa una copia, el script se detiene sin cambiar nada.
  Parte C · las 18 rutas de acompañamiento que salen de «Cali - Yumbo» y de «Cali - Yumbo - Palmira» quedan con
    origen en la zona ZTC_CALI (Cali, Palmira y Yumbo). Cada ruta sigue siendo su propia fila, porque va a un
    destino distinto y tiene su precio. Su destino se liga junto con el resto del acompañamiento.

  El índice único de los servicios (UQ_servicios_conexos_dimensiones) no cambia: ya no hay filas repetidas por
  municipio. El backend lee las zonas en S9-HU-15.22 (issue #526).

  Base: se corre completo en dbTarifario_Nexo_Pruebas, esquema [dbo] (la que usa la aplicación) y en
        dbInformesAutomatizados_Pruebas, esquema [db_NEXO] (la de las pruebas del CI; reemplazar [dbo] por
        [db_NEXO]). Solo toca lo que difiere, así que se puede repetir.
*/

SET XACT_ABORT ON;

------------------------------------------------------------------------------------------------
-- Parte A · tabla de zonas por servicio
------------------------------------------------------------------------------------------------
IF OBJECT_ID(N'[dbo].[tbl_servicios_conexos_zonas]', N'U') IS NULL
    CREATE TABLE [dbo].[tbl_servicios_conexos_zonas] (
        [ServicioConexoId] uniqueidentifier NOT NULL,
        [Extremo] nvarchar(10) NOT NULL,
        [ZonaTarificacion] nvarchar(60) NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL DEFAULT (sysdatetimeoffset())
        , CONSTRAINT [PK_servicios_conexos_zonas] PRIMARY KEY ([ServicioConexoId], [Extremo], [ZonaTarificacion])
        , CONSTRAINT [CK_servicios_conexos_zonas_Extremo] CHECK ([Extremo] IN (N'Origen', N'Destino'))
    );
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[tbl_servicios_conexos_zonas]') AND name = N'IX_servicios_conexos_zonas_ZonaTarificacion')
    CREATE INDEX [IX_servicios_conexos_zonas_ZonaTarificacion] ON [dbo].[tbl_servicios_conexos_zonas] ([ZonaTarificacion]);
IF OBJECT_ID(N'[dbo].[FK_servicios_conexos_zonas_servicios_conexos_ServicioConexoId]', N'F') IS NULL
    ALTER TABLE [dbo].[tbl_servicios_conexos_zonas] ADD CONSTRAINT [FK_servicios_conexos_zonas_servicios_conexos_ServicioConexoId]
        FOREIGN KEY ([ServicioConexoId]) REFERENCES [dbo].[tbl_servicios_conexos] ([Id]) ON DELETE CASCADE;
PRINT N'Parte A: tabla tbl_servicios_conexos_zonas lista.';
GO

------------------------------------------------------------------------------------------------
-- Parte B · «Eje Cafetero»: una sola fila con sus 3 zonas
------------------------------------------------------------------------------------------------
SET XACT_ABORT ON;
DECLARE @base uniqueidentifier = '07985404-264e-45b0-91e7-4aa4efb9750f';   -- la fila original del Excel de costos

DECLARE @copias TABLE (Id uniqueidentifier PRIMARY KEY);                  -- las 15 copias de la parte 1
INSERT INTO @copias VALUES
    ('2ba17a7d-0114-5191-aa1b-ed1c6d5fb43a'),   -- DOSQUEBRADAS
    ('e2f10ffa-8e42-5552-ac98-31fd4a21503d'),   -- SANTA ROSA DE CABAL
    ('54978d77-f833-5d68-956d-358982e6594e'),   -- LA VIRGINIA
    ('7f21f903-c33d-5003-a96d-e43fc8bf18f3'),   -- MANIZALES
    ('e383f3af-6bdc-5be4-a877-e0ea9cec6b7f'),   -- VILLAMARIA
    ('b037d779-2136-5c2f-9d8c-2a22e7d41cd5'),   -- CHINCHINA
    ('a8e246a8-8b28-5718-9d51-e3e232c783fe'),   -- PALESTINA
    ('26b8cf73-b066-5564-bd83-d9ff166c0cbd'),   -- ARMENIA
    ('7f18262a-9fac-5c61-a4bc-bd79cd672b8d'),   -- CALARCA
    ('d42998a5-5cbd-507d-a5c1-40d80dd3b29b'),   -- LA TEBAIDA
    ('0bbe2beb-f3b9-5849-9917-6f5d7cf9441c'),   -- CIRCASIA
    ('a9b22fca-b0ae-55d7-ad62-c0769c5d883e'),   -- MONTENEGRO
    ('5d51cc5d-cdcc-5d30-bc01-5614b94408ca'),   -- QUIMBAYA
    ('fe804017-126a-5c4b-8b0e-57ea5725c004'),   -- FILANDIA
    ('7787013e-27fc-50f6-9601-1099d1a679fd');   -- SALENTO

DECLARE @zonas TABLE (Zona nvarchar(60) PRIMARY KEY);
INSERT INTO @zonas VALUES (N'ZTC_PEREIRA'), (N'ZTC_MANIZALES'), (N'ZTC_ARMENIA');

IF EXISTS (SELECT 1 FROM @zonas z WHERE NOT EXISTS (SELECT 1 FROM [dbo].[tbl_municipios] m WHERE m.ZonaTarificacion = z.Zona))
    THROW 50001, N'Parte B: una de las zonas del Eje Cafetero no está en tbl_municipios. No se cambió nada.', 1;
IF EXISTS (SELECT 1 FROM [dbo].[tbl_cotizacion_conexos] c JOIN @copias x ON x.Id = c.ServicioConexoId)
    THROW 50002, N'Parte B: una cotización ya usa una de las 15 copias del Eje Cafetero. Revisarla antes de borrar. No se cambió nada.', 1;

DECLARE @borradas int, @base_ok int, @zonas_nuevas int;
BEGIN TRANSACTION;
DELETE s FROM [dbo].[tbl_servicios_conexos] s JOIN @copias x ON x.Id = s.Id;
SET @borradas = @@ROWCOUNT;

UPDATE [dbo].[tbl_servicios_conexos]
   SET Origen = N'EJE CAFETERO', OrigenMunicipioId = NULL, UpdatedAt = SYSDATETIMEOFFSET()
 WHERE Id = @base
   AND (Origen <> N'EJE CAFETERO' OR OrigenMunicipioId IS NOT NULL);
SET @base_ok = @@ROWCOUNT;

INSERT INTO [dbo].[tbl_servicios_conexos_zonas] (ServicioConexoId, Extremo, ZonaTarificacion)
SELECT @base, N'Origen', z.Zona
  FROM @zonas z
 WHERE EXISTS (SELECT 1 FROM [dbo].[tbl_servicios_conexos] s WHERE s.Id = @base)
   AND NOT EXISTS (SELECT 1 FROM [dbo].[tbl_servicios_conexos_zonas] x
                    WHERE x.ServicioConexoId = @base AND x.Extremo = N'Origen' AND x.ZonaTarificacion = z.Zona);
SET @zonas_nuevas = @@ROWCOUNT;
COMMIT TRANSACTION;
PRINT CONCAT(N'Parte B: ', @borradas, N' copias borradas; fila «EJE CAFETERO» ajustada: ', @base_ok,
             N'; zonas agregadas: ', @zonas_nuevas, N' (0 si ya estaban).');
GO

------------------------------------------------------------------------------------------------
-- Parte C · acompañamiento desde «Cali - Yumbo» y «Cali - Yumbo - Palmira»: origen en ZTC_CALI
------------------------------------------------------------------------------------------------
SET XACT_ABORT ON;
IF NOT EXISTS (SELECT 1 FROM [dbo].[tbl_municipios] WHERE ZonaTarificacion = N'ZTC_CALI')
    THROW 50003, N'Parte C: la zona ZTC_CALI no está en tbl_municipios. No se cambió nada.', 1;

DECLARE @cali int;
INSERT INTO [dbo].[tbl_servicios_conexos_zonas] (ServicioConexoId, Extremo, ZonaTarificacion)
SELECT s.Id, N'Origen', N'ZTC_CALI'
  FROM [dbo].[tbl_servicios_conexos] s
 WHERE s.Origen IN (N'Cali - Yumbo', N'Cali - Yumbo - Palmira')
   AND s.TipoServicio LIKE N'Acompañante vehicular%'
   AND s.OrigenMunicipioId IS NULL
   AND NOT EXISTS (SELECT 1 FROM [dbo].[tbl_servicios_conexos_zonas] x
                    WHERE x.ServicioConexoId = s.Id AND x.Extremo = N'Origen' AND x.ZonaTarificacion = N'ZTC_CALI');
SET @cali = @@ROWCOUNT;
PRINT CONCAT(N'Parte C: ', @cali, N' rutas de acompañamiento con origen en ZTC_CALI (0 si ya estaban).');

-- Comprobaciones
-- 1. Zonas por servicio. Esperado: «Cali - Yumbo» 12 rutas y «Cali - Yumbo - Palmira» 6 en ZTC_CALI;
--    «EJE CAFETERO» 1 fila en cada una de ZTC_ARMENIA, ZTC_MANIZALES y ZTC_PEREIRA.
SELECT s.TipoServicio, s.Origen, z.Extremo, z.ZonaTarificacion, COUNT(*) AS Servicios
  FROM [dbo].[tbl_servicios_conexos_zonas] z
  JOIN [dbo].[tbl_servicios_conexos] s ON s.Id = z.ServicioConexoId
 GROUP BY s.TipoServicio, s.Origen, z.Extremo, z.ZonaTarificacion
 ORDER BY s.Origen, z.ZonaTarificacion, s.TipoServicio;

-- 2. Todo debe dar 0
SELECT
  (SELECT COUNT(*) FROM [dbo].[tbl_servicios_conexos] WHERE Origen LIKE N'EJE CAFETERO - %') AS CopiasEjeCafetero,
  (SELECT COUNT(*) FROM [dbo].[tbl_servicios_conexos_zonas] z
     WHERE NOT EXISTS (SELECT 1 FROM [dbo].[tbl_municipios] m WHERE m.ZonaTarificacion = z.ZonaTarificacion)) AS ZonasQueNoExisten,
  (SELECT COUNT(*) FROM [dbo].[tbl_servicios_conexos_zonas] z
     JOIN [dbo].[tbl_servicios_conexos] s ON s.Id = z.ServicioConexoId
    WHERE (z.Extremo = N'Origen' AND s.OrigenMunicipioId IS NOT NULL)
       OR (z.Extremo = N'Destino' AND s.DestinoMunicipioId IS NOT NULL)) AS ExtremosConMunicipioYZona;

-- 3. Almacenamiento: 9 tarifas (8 ciudades con municipio y «EJE CAFETERO» por zonas)
SELECT s.Origen, m.Municipio AS MunicipioDeOrigen,
       (SELECT COUNT(*) FROM [dbo].[tbl_servicios_conexos_zonas] z WHERE z.ServicioConexoId = s.Id) AS Zonas
  FROM [dbo].[tbl_servicios_conexos] s
  LEFT JOIN [dbo].[tbl_municipios] m ON m.Id = s.OrigenMunicipioId
 WHERE s.TipoServicio = N'Almacenamiento'
 ORDER BY s.Origen;
GO
