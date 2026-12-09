# Historial de cambios

## 0.3.1

- Apertura y consultas del visor con plazo de cinco minutos y lectura HTTP de hasta 120 segundos por petición, conservando la cancelación.
- Apertura rápida de Parquet y CSV con 12 columnas iniciales y esquema completo; selección ampliable hasta 64 columnas y lectura Parquet sin precarga de bloques completos en la vista inicial.
- Desplazamiento de tablas con celdas ligeras, estilos reutilizados y selección de texto de solo lectura al hacer doble clic o pulsar F2; actualización al soltar el deslizador.
- Pruebas de lectura Parquet remota, transferencia parcial y respuesta de más de 60 segundos, además de una medición reproducible del desplazamiento horizontal.

## 0.3.0

- Descarga de archivos grandes en rangos de 8 MiB, con reanudación automática tras cortes HTTP y presupuesto acotado de reintentos.
- Verificación de ETag, versión, rangos y tamaño descargado; errores de descarga claros y conservación del archivo anterior ante fallos o cancelación.
- Regresión HTTP de 100 MiB con cortes de conexión y comparación SHA-256 del contenido final.

- Copia y movimiento de archivos y carpetas completas con selección múltiple, selector de destino y atajos Ctrl+C, Ctrl+X y Ctrl+V.
- Transferencias dentro de la misma conexión, entre carpetas o buckets, sin descargar el contenido al PC; copia multipart para archivos grandes.
- Inventario previo de conflictos, reemplazo explícito y verificación de todas las copias antes de retirar los originales al mover.
- Progreso y cancelación, conservación de metadatos y etiquetas y actualización de cachés y listados tras operaciones parciales.
- Pruebas de ETags, versiones, copia multipart, HTTP S3 y selector de destino en ambos temas.

## 0.2.1

- Nuevo nombre **Elcano**, inspirado en Juan Sebastián Elcano: interfaz, ejecutable, solución, proyectos, scripts y paquetes portables actualizados.
- Importación de conexiones y preferencias de la versión anterior para el mismo usuario de Windows, conservando los originales y sin sobrescribir la configuración nueva.
- Descripción de la aplicación como cliente independiente compatible con MinIO y S3.
- Licencia MIT para el código propio y documentos de licencia y atribución para las dependencias .NET y nativas.
- Verificación de versiones, binarios nativos y documentos legales antes de generar el ZIP portable.

## 0.2.0

- Caché limitada de carpetas, páginas y recuentos, con precarga gradual y opción para desactivarla.
- Restauración de página, filtro, selección y posición al volver a una carpeta; filtros nuevos limpios y acción para borrarlos.
- Indicador de caché y hora de actualización del listado.
- Ordenación de la vista previa respetando tipos numéricos y fechas, incluidos enteros y decimales de alta precisión.
- Autocompletado correcto de columnas entre comillas con espacios, guiones y comillas escapadas.
- Selector de hasta 64 columnas del resultado, indicadores de límites y recortes y representación diferenciada de NULL.
- Encabezados que conservan los guiones bajos de los nombres originales.
- Diagnósticos sin mensajes SQL ni credenciales y opción para copiar la referencia de un fallo.
- Código del estado de la ventana organizado por responsabilidad y acceso S3 inyectable para pruebas.
- Pruebas de interfaz WPF mantenidas en el repositorio y flujo de compilación y pruebas en Windows.
- Generación de ZIP portable completo y suma SHA-256.
