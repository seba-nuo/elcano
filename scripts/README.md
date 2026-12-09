# Para qué sirve la carpeta scripts

Contiene atajos de PowerShell para **desarrollar, probar y distribuir** Elcano. No son servicios en segundo plano ni se ejecutan al abrir el cliente portable. Si solo quieres usar la aplicación, abre `artifacts/Elcano-win-x64/Elcano.exe`.

`publish.ps1` llama a `verify-licenses.ps1` antes de generar el ZIP. Comprueba
que el portable incluya la licencia MIT, los avisos de terceros y los documentos
inventariados, y que sus dependencias y binarios nativos correspondan a las
versiones revisadas. También puedes ejecutarlo directamente con
`./scripts/verify-licenses.ps1 -PublishedDirectory artifacts/Elcano-win-x64`.

Ejecuta los comandos desde la raíz del repositorio:

| Archivo | Qué hace | Comando |
| --- | --- | --- |
| `common.ps1` | Configura el SDK local o instalado, las cachés de NuGet y la función que comprueba errores de `dotnet`. Lo cargan los otros scripts. | No hace falta ejecutarlo por separado. |
| `run.ps1` | Compila si hay cambios y abre la aplicación WPF en modo Release. | `.\scripts\run.ps1` |
| `publish.ps1` | Prepara `httpfs`, genera la carpeta portable de Windows x64, un ZIP y su SHA-256. Acepta `-OutputDirectory`, `-PackageVersion` y `-NoRestore` para una solución ya compilada. | `.\scripts\publish.ps1` |
| `verify-licenses.ps1` | Verifica versiones, binarios nativos y licencias incluidas en una carpeta portable. Lo ejecuta también `publish.ps1`. | `.\scripts\verify-licenses.ps1 -PublishedDirectory artifacts/Elcano-win-x64` |
| `test.ps1` | Comprueba perfiles cifrados, Parquet, CSV, TXT y caché. Con `-FolderProtocol`, prueba ZIP, paginación, eliminación recursiva, cancelación y errores parciales contra un S3 simulado local. Con `-Integration`, prueba los dos MinIO locales usando buckets temporales que elimina al terminar. | `.\scripts\test.ps1`, `.\scripts\test.ps1 -FolderProtocol` o `.\scripts\test.ps1 -Integration` |
| `seed-samples.ps1` | Genera cinco Parquet, dos CSV y un TXT sintéticos por servidor; los sube y verifica su vista previa. Con `-PaginationFiles` añade objetos para probar páginas. | `.\scripts\seed-samples.ps1 -UseLocalLabCredentials` |

Las cachés, archivos generados y copias locales de los ejemplos se guardan bajo `.local/`, excluido de Git. La aplicación publicada se guarda en `artifacts/`. La primera restauración de paquetes o descarga de `httpfs` requiere Internet.

`test.ps1 -Ui` ejecuta las pruebas WPF mantenidas en el repositorio y deja capturas de ambos temas en `TestResults/UI/`, también excluido de Git. `-NoBuild` reutiliza una compilación Release anterior y evita restaurar o compilar otra vez. Los modos `-Ui`, `-FolderProtocol` y `-Integration` se ejecutan por separado. GitHub Actions ejecuta los modos sin servidores externos y publica el ZIP como artefacto de la compilación.

`test.ps1 -PreviewProtocol` sirve un Parquet real desde un servidor HTTP local con soporte de rangos y comprueba la lectura mediante DuckDB/httpfs, el esquema completo y la reducción de bytes de la vista rápida. Añade `-SlowPreview` para retrasar las respuestas 65 segundos y comprobar una apertura que supera el antiguo plazo de 60 segundos. Este caso lento es opcional; GitHub Actions ejecuta el caso rápido. Todos los modos se ejecutan por separado. Las pruebas WPF también escriben `TestResults/UI/scroll-performance.txt` con la duración de 24 desplazamientos horizontales y la cantidad máxima de celdas y controles de texto realizados.

## Ejemplos Parquet persistentes

El generador usa por defecto `http://localhost:9000` y `http://localhost:9100`, con región `us-east-1`. Crea el bucket **`elcano-demo`** si aún no existe. Cada ejecución crea una carpeta `muestras-FECHA-HORA-ID/` diferente para conservar los ejemplos de ejecuciones anteriores.

| Archivo | Filas | Qué permite probar |
| --- | ---: | --- |
| `01_ventas_2026.parquet` | 240 | Fechas, importes decimales, booleanos y el límite de 200 filas de la vista previa. |
| `02_clientes_unicode.parquet` | 30 | Acentos, caracteres chinos y valores nulos. Todos los datos son ficticios. |
| `03_tipos_y_nulos.parquet` | 12 | Tipos numéricos, fecha/hora, nulos, listas y estructuras anidadas. |
| `04_eventos_100000.parquet` | 100 000 | Un archivo con más filas que la vista previa, comprimido con ZSTD. |
| `05_vacio_con_esquema.parquet` | 0 | Un Parquet vacío que conserva nombres y tipos de columnas. |
| `06_ventas.csv` | 3 | CSV con comas, BOM UTF-8, importes y consultas SQL. |
| `07_clientes.csv` | 2 | CSV con punto y coma, Unicode y separadores dentro de campos entre comillas. |
| `08_notas.txt` | — | Vista de texto con saltos de línea y acentos. |

Los Parquet incluyen `servidor_origen`, que identifica el endpoint y ayuda a comprobar que estás mirando el MinIO seleccionado. El generador verifica cada archivo mediante el mismo lector remoto que usa la aplicación. Deja un `manifest.json` con las claves S3, cantidades de filas, columnas y tamaños dentro de `.local/sample-data/ID/`.

Para añadir 450 archivos solo al servidor del puerto 9000:

```powershell
.\scripts\seed-samples.ps1 -UseLocalLabCredentials -Endpoints @('http://localhost:9000') -PaginationFiles 450
```

Se crean en **muestras-FECHA-HORA-ID/paginacion/**, alternando Parquet, CSV y TXT. El script comprueba tres páginas de **200 + 200 + 50** objetos. Cada ejecución utiliza una carpeta nueva y conserva los archivos existentes.

Con `-UseLocalLabCredentials`, el script lee únicamente `MINIO_ROOT_USER` y `MINIO_ROOT_PASSWORD` de `.local/minio-lab/.env`. No muestra esas claves y restaura las variables de entorno anteriores al finalizar. No ejecuta el contenido del `.env`.

Para usar otras credenciales, define `ELCANO_SAMPLE_ACCESS_KEY` y `ELCANO_SAMPLE_SECRET_KEY` en tu sesión y omite ese modificador. Puedes indicar `-Endpoints`, `-Bucket` y `-Region`. Estas operaciones necesitan permisos para listar buckets, crear el bucket si no existe, subir objetos y leerlos.

En Elcano: conecta el servidor, selecciona **elcano-demo**, entra en la carpeta **muestras-…** y haz doble clic en un Parquet. Si el bucket se creó después de conectar, vuelve a pulsar **Conectar** para recargar la lista de buckets.
