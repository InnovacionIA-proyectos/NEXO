/*
  S9-HU-14.5 · Corregir las líneas guardadas con 1 + 1 por el retorno de contenedor (issue #481)

  Cuando el comercial marcaba «Retorna contenedor», Nueva solicitud y la importación de Excel le cambiaban las
  horas a la línea a 1 h de cargue + 1 h de descargue. Así la línea quedaba como si el viaje con la carga durara
  1 + 1, y su piso SICE-TAC salía más bajo. El 1 + 1 es solo del tramo vacío del retorno, que el backend calcula
  aparte. Este script deja esas líneas con 4 + 4, el valor por defecto del viaje con la carga.

  Qué toca: líneas de Cupo, Carga suelta y Extradimensionado, con retorno de contenedor y guardadas con 1 + 1, de
  solicitudes abiertas (Pendiente, En Costeo o Autocosteada).
  Qué no toca:
    - Solicitudes Entregadas o Descartadas: su precio ya se le dio al comercial.
    - Líneas de Devolución de contenedor: en ellas 1 + 1 es correcto, porque son en sí mismas un tramo vacío.
    - Líneas con 1 + 1 sin retorno de contenedor: el mínimo de 4 + 4 aplica hacia adelante.

  Después: las líneas con flete automático (AutoResuelta) hay que recostearlas para que el piso y el flete se
  calculen con 4 + 4. No hay endpoint para eso: el backend las encola con el mensaje del costeo en segundo plano
  (clsRecostearLineaConsumer). El script lista cuáles son. Las de flete puesto a mano conservan su valor.

  Se puede repetir: solo toca líneas que siguen con 1 + 1. Hay que volver a correrlo cuando se desplieguen
  S9-HU-14.3 (administracion#607) y HU-005.16 (clientepro-frontend#174), que corrigen la causa en las pantallas,
  por las líneas que se creen mientras tanto.

  Base: dbTarifario_Nexo_Pruebas, esquema [dbo] (la que usa la aplicación). Es corrección de datos: no se corre en
        la base del CI.
*/

SET XACT_ABORT ON;
SET NOCOUNT ON;

-- Vista previa
SELECT s.Estado AS EstadoSolicitud, l.ClaseViaje, l.EstadoLinea, COUNT(*) AS Lineas
  FROM [dbo].[tbl_lineas_solicitud] l
  JOIN [dbo].[tbl_solicitudes] s ON s.Id = l.SolicitudId
 WHERE l.RetornaContenedor = 1
   AND l.HorasCargue = 1 AND l.HorasDescargue = 1
   AND l.ClaseViaje IN (N'Cupo', N'CargaSuelta', N'Extradimensionado')
   AND ISNULL(l.LineaNegocio, N'') <> N'DevolucionContenedor'
   AND s.Estado IN (N'Pendiente', N'EnCosteo', N'Autocosteada')
 GROUP BY s.Estado, l.ClaseViaje, l.EstadoLinea;

DECLARE @corregidas TABLE (LineaId uniqueidentifier, SolicitudId uniqueidentifier, NumeroLinea int, EstadoLinea nvarchar(20));

BEGIN TRANSACTION;
UPDATE l
   SET l.HorasCargue = 4, l.HorasDescargue = 4, l.UpdatedAt = SYSDATETIMEOFFSET()
OUTPUT inserted.Id, inserted.SolicitudId, inserted.NumeroLinea, inserted.EstadoLinea INTO @corregidas
  FROM [dbo].[tbl_lineas_solicitud] l
  JOIN [dbo].[tbl_solicitudes] s ON s.Id = l.SolicitudId
 WHERE l.RetornaContenedor = 1
   AND l.HorasCargue = 1 AND l.HorasDescargue = 1
   AND l.ClaseViaje IN (N'Cupo', N'CargaSuelta', N'Extradimensionado')
   AND ISNULL(l.LineaNegocio, N'') <> N'DevolucionContenedor'
   AND s.Estado IN (N'Pendiente', N'EnCosteo', N'Autocosteada');
COMMIT TRANSACTION;

DECLARE @n int = (SELECT COUNT(*) FROM @corregidas);
PRINT CONCAT(N'Líneas corregidas a 4 + 4: ', @n, N'.');

-- Líneas que el backend debe recostear (flete automático)
SELECT c.LineaId, c.SolicitudId, c.NumeroLinea, c.EstadoLinea
  FROM @corregidas c
 WHERE c.EstadoLinea = N'AutoResuelta'
 ORDER BY c.SolicitudId, c.NumeroLinea;

-- Comprobación: debe dar 0
SELECT COUNT(*) AS LineasAbiertasConRetornoEn1Mas1
  FROM [dbo].[tbl_lineas_solicitud] l
  JOIN [dbo].[tbl_solicitudes] s ON s.Id = l.SolicitudId
 WHERE l.RetornaContenedor = 1
   AND l.HorasCargue = 1 AND l.HorasDescargue = 1
   AND l.ClaseViaje IN (N'Cupo', N'CargaSuelta', N'Extradimensionado')
   AND ISNULL(l.LineaNegocio, N'') <> N'DevolucionContenedor'
   AND s.Estado IN (N'Pendiente', N'EnCosteo', N'Autocosteada');
GO
