/*
  S9-HU-15.12 · Servicios conexos ligados a nuestros municipios · parte 1 (issue #484)

  Hoy cada servicio conexo sabe su ciudad solo como texto («MEDELLIN»), mientras las líneas guardan el id del
  municipio. Esta parte le da a los conexos el mismo id, para que el backend los busque por municipio (S9-HU-15.13).

  Parte A · columnas OrigenMunicipioId y DestinoMunicipioId (aceptan vacío), con llave foránea a tbl_municipios e
    índice. Vacías significan «sin municipio» (por ejemplo, el precinto, cuya ruta es un tipo y no una ciudad).
  Parte B · quita los datos de prueba: borra «Almacenamiento Pereira» y «Almacenamiento Armenia» (creadas el
    17-nov-2026, ninguna cotización las usa) y devuelve «Almacenamiento Medellín» a $36.486,52, como en el seeder.
  Parte C · liga a su municipio las 8 tarifas de almacenamiento por ciudad y las 21 de ITR (por la ciudad del
    puerto), y carga «Eje Cafetero» como una fila por municipio (16) con el mismo precio. Cada fila lleva el
    municipio en el nombre («EJE CAFETERO - PEREIRA») porque el backend de hoy no acepta dos conexos con los mismos
    textos. La fila que ya existía queda como la de Pereira. Las otras 15 tienen Id fijo, igual al del seeder.

  Pendiente para la parte 2 (con negocio): las regiones de acompañamiento y las rutas de acompañamiento.

  Base: se puede correr completo en dbTarifario_Nexo_Pruebas, esquema [dbo] (la que usa la aplicación) y en
        dbInformesAutomatizados_Pruebas, esquema [db_NEXO] (la de las pruebas del CI; reemplazar [dbo] por
        [db_NEXO]). La parte B no encuentra nada en el CI, y las filas de prueba propias del CI no se tocan.
        Solo toca lo que difiere, así que se puede repetir.
*/

SET XACT_ABORT ON;

------------------------------------------------------------------------------------------------
-- Parte A · columnas, llaves foráneas e índices
------------------------------------------------------------------------------------------------
IF COL_LENGTH(N'[dbo].[tbl_servicios_conexos]', N'OrigenMunicipioId') IS NULL
    ALTER TABLE [dbo].[tbl_servicios_conexos] ADD [OrigenMunicipioId] int NULL;
IF COL_LENGTH(N'[dbo].[tbl_servicios_conexos]', N'DestinoMunicipioId') IS NULL
    ALTER TABLE [dbo].[tbl_servicios_conexos] ADD [DestinoMunicipioId] int NULL;
GO

IF OBJECT_ID(N'[dbo].[FK_servicios_conexos_municipios_OrigenMunicipioId]', N'F') IS NULL
    ALTER TABLE [dbo].[tbl_servicios_conexos] ADD CONSTRAINT [FK_servicios_conexos_municipios_OrigenMunicipioId]
        FOREIGN KEY ([OrigenMunicipioId]) REFERENCES [dbo].[tbl_municipios] ([Id]);
IF OBJECT_ID(N'[dbo].[FK_servicios_conexos_municipios_DestinoMunicipioId]', N'F') IS NULL
    ALTER TABLE [dbo].[tbl_servicios_conexos] ADD CONSTRAINT [FK_servicios_conexos_municipios_DestinoMunicipioId]
        FOREIGN KEY ([DestinoMunicipioId]) REFERENCES [dbo].[tbl_municipios] ([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[tbl_servicios_conexos]') AND name = N'IX_servicios_conexos_OrigenMunicipioId')
    CREATE INDEX [IX_servicios_conexos_OrigenMunicipioId] ON [dbo].[tbl_servicios_conexos] ([OrigenMunicipioId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[tbl_servicios_conexos]') AND name = N'IX_servicios_conexos_DestinoMunicipioId')
    CREATE INDEX [IX_servicios_conexos_DestinoMunicipioId] ON [dbo].[tbl_servicios_conexos] ([DestinoMunicipioId]);
PRINT N'Parte A: columnas, llaves foráneas e índices listos.';
GO

------------------------------------------------------------------------------------------------
-- Parte B · datos de prueba
------------------------------------------------------------------------------------------------
SET XACT_ABORT ON;
DECLARE @borradas int, @medellin int;
BEGIN TRANSACTION;
DELETE s FROM [dbo].[tbl_servicios_conexos] s
 WHERE s.Id IN ('520ffed0-1fe1-46b8-b5e2-1b0417efc58d', '78f8a5f9-61f2-4264-b38c-58a76d384a1c')
   AND NOT EXISTS (SELECT 1 FROM [dbo].[tbl_cotizacion_conexos] c WHERE c.ServicioConexoId = s.Id);
SET @borradas = @@ROWCOUNT;
UPDATE [dbo].[tbl_servicios_conexos]
   SET CostoUnitario = 36486.52, UpdatedAt = SYSDATETIMEOFFSET()
 WHERE Id = '7e914379-43c3-4e57-9504-9007d2403208' AND CostoUnitario <> 36486.52;
SET @medellin = @@ROWCOUNT;
COMMIT TRANSACTION;
PRINT CONCAT(N'Parte B: ', @borradas, N' tarifas de prueba borradas; Medellín corregido: ', @medellin, N' (0 si ya estaba).');
GO

------------------------------------------------------------------------------------------------
-- Parte C · municipio de cada tarifa
------------------------------------------------------------------------------------------------
SET XACT_ABORT ON;
DECLARE @ciudades TABLE (Origen nvarchar(150) PRIMARY KEY, MunicipioId int NOT NULL);
INSERT INTO @ciudades VALUES
    (N'CALI', 1006),
    (N'MEDELLIN', 1),
    (N'BOGOTA, D.C.', 149),
    (N'CARTAGENA DE INDIAS', 150),
    (N'BARRANQUILLA', 126),
    (N'BUENAVENTURA', 1012),
    (N'GIRARDOTA', 51),
    (N'BUCARAMANGA', 846);

DECLARE @eje TABLE (Id uniqueidentifier PRIMARY KEY, MunicipioId int NOT NULL, Origen nvarchar(150) NOT NULL);
INSERT INTO @eje VALUES
    ('07985404-264e-45b0-91e7-4aa4efb9750f', 832, N'EJE CAFETERO - PEREIRA'),
    ('2ba17a7d-0114-5191-aa1b-ed1c6d5fb43a', 836, N'EJE CAFETERO - DOSQUEBRADAS'),
    ('e2f10ffa-8e42-5552-ac98-31fd4a21503d', 844, N'EJE CAFETERO - SANTA ROSA DE CABAL'),
    ('54978d77-f833-5d68-956d-358982e6594e', 839, N'EJE CAFETERO - LA VIRGINIA'),
    ('7f21f903-c33d-5003-a96d-e43fc8bf18f3', 319, N'EJE CAFETERO - MANIZALES'),
    ('e383f3af-6bdc-5be4-a877-e0ea9cec6b7f', 344, N'EJE CAFETERO - VILLAMARIA'),
    ('b037d779-2136-5c2f-9d8c-2a22e7d41cd5', 324, N'EJE CAFETERO - CHINCHINA'),
    ('a8e246a8-8b28-5718-9d51-e3e232c783fe', 335, N'EJE CAFETERO - PALESTINA'),
    ('26b8cf73-b066-5564-bd83-d9ff166c0cbd', 820, N'EJE CAFETERO - ARMENIA'),
    ('7f18262a-9fac-5c61-a4bc-bd79cd672b8d', 822, N'EJE CAFETERO - CALARCA'),
    ('d42998a5-5cbd-507d-a5c1-40d80dd3b29b', 827, N'EJE CAFETERO - LA TEBAIDA'),
    ('0bbe2beb-f3b9-5849-9917-6f5d7cf9441c', 823, N'EJE CAFETERO - CIRCASIA'),
    ('a9b22fca-b0ae-55d7-ad62-c0769c5d883e', 828, N'EJE CAFETERO - MONTENEGRO'),
    ('5d51cc5d-cdcc-5d30-bc01-5614b94408ca', 830, N'EJE CAFETERO - QUIMBAYA'),
    ('fe804017-126a-5c4b-8b0e-57ea5725c004', 825, N'EJE CAFETERO - FILANDIA'),
    ('7787013e-27fc-50f6-9601-1099d1a679fd', 831, N'EJE CAFETERO - SALENTO');
DECLARE @base uniqueidentifier = '07985404-264e-45b0-91e7-4aa4efb9750f';
DECLARE @ligadas int, @base_ok int, @nuevas int;

BEGIN TRANSACTION;
-- Almacenamiento por ciudad e ITR (la ciudad del puerto)
UPDATE s SET s.OrigenMunicipioId = c.MunicipioId, s.UpdatedAt = SYSDATETIMEOFFSET()
  FROM [dbo].[tbl_servicios_conexos] s
  JOIN @ciudades c ON c.Origen = s.Origen
 WHERE s.TipoServicio IN (N'Almacenamiento', N'ITR')
   AND ISNULL(s.OrigenMunicipioId, -1) <> c.MunicipioId;
SET @ligadas = @@ROWCOUNT;

-- Eje Cafetero: la fila que ya existe queda como la de Pereira
UPDATE s SET s.Origen = e.Origen, s.OrigenMunicipioId = e.MunicipioId, s.UpdatedAt = SYSDATETIMEOFFSET()
  FROM [dbo].[tbl_servicios_conexos] s
  JOIN @eje e ON e.Id = s.Id
 WHERE s.Id = @base
   AND (s.Origen <> e.Origen OR ISNULL(s.OrigenMunicipioId, -1) <> e.MunicipioId);
SET @base_ok = @@ROWCOUNT;

-- y las otras 15, copiando servicio, unidad, costo, precio de venta y vigencia de esa fila
INSERT INTO [dbo].[tbl_servicios_conexos]
       (Id, CodigoServicio, TipoServicio, Categoria, Origen, Destino, Puerto, Ruta, TipoMaquina, Unidad,
        CostoUnitario, PrecioVenta, Vigencia, Activo, ActualizadoPor, OrigenMunicipioId, DestinoMunicipioId)
SELECT e.Id, b.CodigoServicio, b.TipoServicio, b.Categoria, e.Origen, b.Destino, b.Puerto, b.Ruta, b.TipoMaquina, b.Unidad,
       b.CostoUnitario, b.PrecioVenta, b.Vigencia, b.Activo, b.ActualizadoPor, e.MunicipioId, NULL
  FROM @eje e
 CROSS JOIN [dbo].[tbl_servicios_conexos] b
 WHERE b.Id = @base AND e.Id <> @base
   AND NOT EXISTS (SELECT 1 FROM [dbo].[tbl_servicios_conexos] x WHERE x.Id = e.Id);
SET @nuevas = @@ROWCOUNT;
COMMIT TRANSACTION;
PRINT CONCAT(N'Parte C: ', @ligadas, N' tarifas de almacenamiento e ITR ligadas; Eje Cafetero: ', @base_ok,
             N' fila existente ajustada y ', @nuevas, N' filas nuevas (0 si ya estaban).');

-- Comprobaciones
SELECT TipoServicio, COUNT(*) AS Tarifas, SUM(CASE WHEN OrigenMunicipioId IS NOT NULL THEN 1 ELSE 0 END) AS ConMunicipio
  FROM [dbo].[tbl_servicios_conexos]
 WHERE TipoServicio IN (N'Almacenamiento', N'ITR')
 GROUP BY TipoServicio;                       -- esperado en la base de la app: Almacenamiento 24/24, ITR 21/21
SELECT s.Origen, m.Municipio, m.Departamento, s.CostoUnitario
  FROM [dbo].[tbl_servicios_conexos] s
  LEFT JOIN [dbo].[tbl_municipios] m ON m.Id = s.OrigenMunicipioId
 WHERE s.TipoServicio = N'Almacenamiento'
 ORDER BY s.Origen;
GO
