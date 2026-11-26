/*
  S9-HU-19.8 · Columna «Carrocería» en tarifas de plaza y en las líneas de la solicitud (issue #490)

  Tarifas de plaza (ítem 9): una tarifa de furgón y una de estacas para la misma ruta y vehículo hoy
  no se pueden distinguir. La tarifa gana un campo «Carrocería», opcional. Una tarifa sin carrocería
  sigue aplicando a cualquier carrocería (eso lo resuelve el backend en S9-HU-19.9).

  Líneas de la solicitud (ítem 18): la carrocería solo se guardaba junto con el vehículo
  (tbl_configuraciones_vehiculo) y se perdía cuando la línea llegaba sin vehículo. La línea gana su
  propia columna. En Contenedor la carrocería es siempre PORTACONTENEDORES (decisión del 25-nov-2026).

  Parte A · estructura. Se puede correr varias veces sin error.
    1. Columna Carroceria en tbl_tarifas_plaza, tbl_tarifas_plaza_historico y tbl_lineas_solicitud.
    2. La restricción UQ_tarifas_plaza_dimensiones pasa de 7 a 8 columnas (suma Carroceria), para
       aceptar dos tarifas que solo difieren en la carrocería. Dos tarifas sin carrocería y con lo
       demás igual siguen siendo duplicadas.
    3. El trigger TRG_tarifas_plaza_historico copia la carrocería anterior al histórico, y también
       guarda historia cuando lo único que cambia es la carrocería.

  Parte B · llena la carrocería de las líneas que ya existen. Solo toca líneas sin carrocería
    (o de Contenedor con otra), así que se puede repetir.
    - Las de Contenedor quedan con PORTACONTENEDORES.
    - Las que tienen vehículo toman la carrocería de su configuración.
    - Las que no tienen de dónde sacarla se quedan vacías (la carrocería no es obligatoria).
    Se puede correr ya: el backend de hoy ignora la columna. Hay que correrla otra vez después de
    desplegar S9-HU-19.9, para las líneas que se creen mientras tanto.

  Base: dbTarifario_Nexo_Pruebas, esquema [dbo] (la que usa la aplicación): partes A y B.
        dbInformesAutomatizados_Pruebas, esquema [db_NEXO] (base de las pruebas del CI): solo la
        parte A, para que tenga la misma estructura. Reemplazar [dbo] por [db_NEXO].
*/

------------------------------------------------------------------------------------------------
-- Parte A.1 · columnas
------------------------------------------------------------------------------------------------
IF COL_LENGTH(N'[dbo].[tbl_tarifas_plaza]', N'Carroceria') IS NULL
BEGIN
    ALTER TABLE [dbo].[tbl_tarifas_plaza] ADD [Carroceria] nvarchar(100) NULL;
    PRINT N'Parte A.1: columna Carroceria agregada en tbl_tarifas_plaza.';
END
ELSE
    PRINT N'Parte A.1: tbl_tarifas_plaza ya tenía la columna Carroceria.';

IF COL_LENGTH(N'[dbo].[tbl_tarifas_plaza_historico]', N'Carroceria') IS NULL
BEGIN
    ALTER TABLE [dbo].[tbl_tarifas_plaza_historico] ADD [Carroceria] nvarchar(100) NULL;
    PRINT N'Parte A.1: columna Carroceria agregada en tbl_tarifas_plaza_historico.';
END
ELSE
    PRINT N'Parte A.1: tbl_tarifas_plaza_historico ya tenía la columna Carroceria.';

IF COL_LENGTH(N'[dbo].[tbl_lineas_solicitud]', N'Carroceria') IS NULL
BEGIN
    ALTER TABLE [dbo].[tbl_lineas_solicitud] ADD [Carroceria] nvarchar(100) NULL;
    PRINT N'Parte A.1: columna Carroceria agregada en tbl_lineas_solicitud.';
END
ELSE
    PRINT N'Parte A.1: tbl_lineas_solicitud ya tenía la columna Carroceria.';
GO

------------------------------------------------------------------------------------------------
-- Parte A.2 · la restricción de tarifa duplicada incluye la carrocería
------------------------------------------------------------------------------------------------
SET XACT_ABORT ON;

IF NOT EXISTS (
    SELECT 1
      FROM sys.indexes i
      JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
      JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
     WHERE i.object_id = OBJECT_ID(N'[dbo].[tbl_tarifas_plaza]')
       AND i.name = N'UQ_tarifas_plaza_dimensiones'
       AND c.name = N'Carroceria')
BEGIN
    BEGIN TRANSACTION;

    IF EXISTS (SELECT 1 FROM sys.key_constraints
                WHERE name = N'UQ_tarifas_plaza_dimensiones'
                  AND parent_object_id = OBJECT_ID(N'[dbo].[tbl_tarifas_plaza]'))
        ALTER TABLE [dbo].[tbl_tarifas_plaza] DROP CONSTRAINT [UQ_tarifas_plaza_dimensiones];

    ALTER TABLE [dbo].[tbl_tarifas_plaza] ADD CONSTRAINT [UQ_tarifas_plaza_dimensiones]
        UNIQUE ([LineaNegocio], [ClaseViaje], [OrigenMunicipioId], [DestinoMunicipioId],
                [ClaseContenedor], [PesoId], [TipoVehiculo], [Carroceria]);

    COMMIT TRANSACTION;
    PRINT N'Parte A.2: UQ_tarifas_plaza_dimensiones ahora tiene 8 columnas (incluye Carroceria).';
END
ELSE
    PRINT N'Parte A.2: UQ_tarifas_plaza_dimensiones ya incluía Carroceria; no se cambió nada.';
GO

------------------------------------------------------------------------------------------------
-- Parte A.3 · el trigger del histórico copia la carrocería
------------------------------------------------------------------------------------------------
CREATE OR ALTER TRIGGER [dbo].[TRG_tarifas_plaza_historico]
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

PRINT N'Parte A.3: TRG_tarifas_plaza_historico copia la carrocería.';
GO

------------------------------------------------------------------------------------------------
-- Parte B · carrocería de las líneas que ya existen
------------------------------------------------------------------------------------------------
-- Vista previa: qué recibiría cada línea.
SELECT l.ClaseViaje,
       CASE WHEN l.ClaseViaje = N'Contenedor' THEN N'PORTACONTENEDORES'
            ELSE c.Carroceria END AS CarroceriaQueRecibe,
       COUNT(*) AS Lineas
  FROM [dbo].[tbl_lineas_solicitud] l
  LEFT JOIN [dbo].[tbl_configuraciones_vehiculo] c ON c.Id = l.ConfigVehiculoId
 WHERE (l.ClaseViaje = N'Contenedor' AND ISNULL(l.Carroceria, N'') <> N'PORTACONTENEDORES')
    OR (ISNULL(l.ClaseViaje, N'') <> N'Contenedor' AND l.Carroceria IS NULL AND c.Carroceria IS NOT NULL)
 GROUP BY l.ClaseViaje, CASE WHEN l.ClaseViaje = N'Contenedor' THEN N'PORTACONTENEDORES' ELSE c.Carroceria END
 ORDER BY l.ClaseViaje, CarroceriaQueRecibe;

DECLARE @contenedor int, @conVehiculo int;

BEGIN TRANSACTION;

UPDATE [dbo].[tbl_lineas_solicitud]
   SET Carroceria = N'PORTACONTENEDORES'
 WHERE ClaseViaje = N'Contenedor'
   AND ISNULL(Carroceria, N'') <> N'PORTACONTENEDORES';

SET @contenedor = @@ROWCOUNT;

UPDATE l
   SET l.Carroceria = c.Carroceria
  FROM [dbo].[tbl_lineas_solicitud] l
  JOIN [dbo].[tbl_configuraciones_vehiculo] c ON c.Id = l.ConfigVehiculoId
 WHERE l.Carroceria IS NULL
   AND c.Carroceria IS NOT NULL
   AND ISNULL(l.ClaseViaje, N'') <> N'Contenedor';

SET @conVehiculo = @@ROWCOUNT;

COMMIT TRANSACTION;

PRINT CONCAT(N'Parte B: ', @contenedor, N' líneas de Contenedor quedaron con PORTACONTENEDORES.');
PRINT CONCAT(N'Parte B: ', @conVehiculo, N' líneas tomaron la carrocería de su vehículo.');

-- Resultado por clase de viaje.
SELECT ClaseViaje,
       COUNT(*) AS Lineas,
       SUM(CASE WHEN Carroceria IS NOT NULL THEN 1 ELSE 0 END) AS ConCarroceria,
       SUM(CASE WHEN Carroceria IS NULL THEN 1 ELSE 0 END) AS SinCarroceria
  FROM [dbo].[tbl_lineas_solicitud]
 GROUP BY ClaseViaje
 ORDER BY ClaseViaje;

-- Comprobaciones: las dos deben dar 0.
SELECT COUNT(*) AS ContenedorSinPortacontenedores
  FROM [dbo].[tbl_lineas_solicitud]
 WHERE ClaseViaje = N'Contenedor'
   AND ISNULL(Carroceria, N'') <> N'PORTACONTENEDORES';

SELECT COUNT(*) AS LineaDistintaDeSuVehiculo
  FROM [dbo].[tbl_lineas_solicitud] l
  JOIN [dbo].[tbl_configuraciones_vehiculo] c ON c.Id = l.ConfigVehiculoId
 WHERE c.Carroceria IS NOT NULL
   AND ISNULL(l.ClaseViaje, N'') <> N'Contenedor'
   AND ISNULL(l.Carroceria, N'') <> c.Carroceria;
GO
