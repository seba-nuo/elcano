# Lectura y desplazamiento del visor

## Decisiones

El plazo de apertura y consulta es de cinco minutos. DuckDB/httpfs utiliza un plazo de 120 segundos por petición HTTP; el token de la operación controla el plazo total y la cancelación. El comando no añade otro límite independiente. Cancelar una petición nativa en curso puede requerir esperar a que el transporte devuelva el control.

La vista inicial proyecta 12 columnas y conserva el esquema completo. **Columnas** permite seleccionar entre 1 y 64 columnas de cualquier posición; las consultas manuales mantienen el máximo de 64. La lectura Parquet inicial desactiva la precarga de bloques completos de columnas para limitar el trabajo necesario antes de obtener las primeras 200 filas. El tamaño de páginas y grupos de filas del archivo sigue determinando los bytes mínimos que hay que leer. CSV requiere lectura secuencial y detección de formato: no obtiene las mismas ventajas de acceso por rangos que Parquet.

La caché de metadatos Parquet y HTTP dura una operación. Cada consulta conserva su base de datos aislada y su secreto temporal; no se mantiene una base nativa entre conexiones. La caché externa de datos de DuckDB sigue desactivada y se conserva la caché de vistas de 16 MiB y 12 entradas. Así se evita retener archivos completos o añadir una caché nativa sin un presupuesto independiente.

La tabla dibuja `TextBlock` y comparte estilos por columna. Solo la celda activada mediante doble clic o F2 crea un `TextBox` de solo lectura para seleccionar texto. Tanto los datos como el esquema permiten copiar celdas con Ctrl+C. Se mantienen la virtualización de filas y columnas, el reciclaje y los anchos fijos. El arrastre del deslizador difiere la actualización hasta soltarlo. No se utiliza una caché de bitmaps que consuma memoria adicional o desenfoque texto.

## Mediciones locales

Mediciones de desarrollo del 9 de diciembre de 2026; no son garantías de tiempo para otros equipos, redes o archivos.

| Prueba | Referencia | Cambio |
| --- | ---: | ---: |
| 24 desplazamientos horizontales, 200 filas y 64 columnas | 15 014 ms | 3 926 ms |
| Máximo de celdas realizadas durante esa prueba | 80 | 80 |
| Máximo de editores de texto durante el desplazamiento | 80 | 0 |
| Bytes leídos por HTTP, Parquet de 37 763 734 bytes | 37 816 256 (consulta de 64 columnas) | 7 353 050 (apertura de 12 columnas) |

La prueba HTTP verifica los valores de las primeras y últimas filas de la vista, el esquema completo y que los bytes leídos sean menos de la mitad que en la consulta de 64 columnas. La medición de desplazamiento usa 64 columnas explícitas en ambos casos: la reducción inicial a 12 no interviene en esa comparación. Los tiempos no tienen un umbral de aprobado dependiente del rendimiento del equipo; la prueba exige que se mantenga la virtualización y que no se creen editores durante el desplazamiento.

Para reproducir las comprobaciones desde la raíz del repositorio:

```powershell
./scripts/test.ps1 -PreviewProtocol
./scripts/test.ps1 -PreviewProtocol -SlowPreview -NoBuild
./scripts/test.ps1 -Ui
```

El caso lento retrasa las respuestas iniciales 65 segundos y debe completar la vista previa. El informe de desplazamiento se guarda en `TestResults/UI/scroll-performance.txt`; las mediciones HTTP se imprimen en la consola. Estas pruebas no requieren Docker, credenciales reales ni un servidor MinIO.

## Fuentes

- [DuckDB: lectura parcial y proyección de Parquet sobre HTTP](https://duckdb.org/docs/lts/core_extensions/httpfs/https).
- [DuckDB: filtros y proyección de columnas Parquet](https://duckdb.org/docs/data/parquet).
- [DuckDB: configuración del motor](https://duckdb.org/docs/stable/configuration/overview).
- [WPF: virtualización de columnas de DataGrid](https://learn.microsoft.com/en-us/dotnet/api/system.windows.controls.datagrid.enablecolumnvirtualization?view=windowsdesktop-10.0).
- [WPF: tamaños de filas y columnas de DataGrid](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/controls/sizing-options-in-the-datagrid-control).
