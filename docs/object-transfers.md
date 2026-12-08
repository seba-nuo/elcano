# Copia y movimiento de objetos

## Elección de implementación

La interfaz combina las acciones «Copiar a… / Mover a…» con una selección
interna para copiar, cortar y pegar. El selector permite navegar por páginas,
cambiar de bucket y escribir prefijos nuevos. La selección múltiple afecta
a los elementos visibles de la página, sin recorrer otros niveles implícitamente.

Las transferencias se limitan a una conexión. Se utiliza `CopyObject` para
evitar descargar y volver a subir el contenido por el cliente. El inventario
recorre los prefijos seleccionados sin delimitador, conservando las carpetas
vacías representadas por objetos terminados en `/`. Se comprueban las colisiones
antes de modificar datos y se rechazan rutas idénticas o solapadas.

El cliente mantiene una solicitud de copia a la vez. Los inventarios y recibos
de copia se transmiten a archivos JSONL temporales; no se retiene el árbol
completo ni el contenido de los objetos en memoria. El progreso se notifica
como máximo aproximadamente cada 100 ms, además de cambios de fase y finalización.

Por encima de 512 MiB se usa `UploadPartCopy`, con partes de 64 MiB o mayores
si hacen falta para respetar las 10 000 partes. Las partes nunca superan 5 GiB.
Se conservan metadatos de usuario, cabeceras descriptivas y etiquetas. El destino
aplica sus valores predeterminados de cifrado y almacenamiento; no se copian ACL,
historial de versiones ni políticas de retención del origen. Un fallo o cancelación
intenta abortar la carga multipart con un token de limpieza independiente.
Si esa limpieza falla, se informa de la carga incompleta pendiente.

## Verificación y movimiento

1. El inventario registra claves, tamaños, ETags y el estado esperado del destino.
2. Se verifica el origen antes de copiar y se envían las precondiciones S3 para
   origen y destino. Si existe una versión del origen, se fija en la copia.
3. Se revisan tamaño, ETag confirmado por el servidor y versión del destino.
   El ETag multipart puede ser distinto del ETag original; no se usa como
   checksum del contenido entre origen y destino.
4. Solo cuando todas las copias terminan, mover recorre sus recibos. Antes de
   cada eliminación vuelve a comprobar origen y destino y envía `If-Match`.
   No elimina por prefijo ni vuelve a listar para decidir qué borrar.
5. Los errores y cancelaciones incluyen recuentos confirmados. No se intenta
   revertir escrituras anteriores ni eliminar las copias que ya terminaron.

Estas verificaciones reducen el riesgo y detectan cambios observados, pero no
crean una transacción ni un bloqueo distribuido. El listado tampoco representa
una instantánea atómica de la carpeta. Las versiones de MinIO Community que
ignoran `If-Match` en `DeleteObject` requieren evitar escrituras concurrentes.
Una solicitud cuyo resultado no llega a confirmarse puede haber terminado en
el servidor. La interfaz pide revisar el resultado y refresca los listados tras
operaciones parciales. No se promete deshacer una eliminación ni purgar versiones.

## Pruebas

- `ObjectTransferChecks`: más de mil objetos, carpetas vacías, selección mixta,
  colisiones, destinos solapados, cambios de ETag/versión, copia multipart,
  preservación de metadatos y etiquetas, cancelación y eliminación en dos fases.
- `FolderProtocolChecks`: solicitudes HTTP reales del SDK contra S3 simulado,
  con claves Unicode y caracteres reservados, cabeceras condicionales y
  comprobación de que no se descargan objetos durante la copia.
- `Elcano.UiTests`: selección múltiple, portapapeles interno entre buckets,
  limpieza al cambiar de conexión, selector paginado, prefijos nuevos y capturas
  de ambos temas.

## Fuentes oficiales consultadas

- [AWS: copiar, mover y renombrar objetos](https://docs.aws.amazon.com/AmazonS3/latest/userguide/copy-object.html).
- [AWS: CopyObject y condiciones de origen/destino](https://docs.aws.amazon.com/AmazonS3/latest/API/API_CopyObject.html).
- [AWS: UploadPartCopy](https://docs.aws.amazon.com/AmazonS3/latest/API/API_UploadPartCopy.html).
- [AWS: DeleteObject](https://docs.aws.amazon.com/AmazonS3/latest/API/API_DeleteObject.html).
- [AWS SDK .NET v4: CopyPartRequest](https://docs.aws.amazon.com/sdkfornet/v4/apidocs/items/S3/TCopyPartRequest.html).
- [MinIO: reporte de condiciones ignoradas en DeleteObject](https://github.com/minio/minio/issues/21677).
- [MinIO AIStor: compatibilidad de operaciones condicionales](https://docs.min.io/aistor/developers/s3-api-compatibility/).
