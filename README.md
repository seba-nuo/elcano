# Elcano

Aplicación de escritorio independiente para **Windows**, compatible con **MinIO** y la API S3, que permite explorar archivos, subir y descargar objetos y visualizar archivos **Parquet, CSV y TXT**. Está desarrollada en C# con WPF y utiliza DuckDB integrado para consultar tablas.

El nombre está inspirado en el navegante [Juan Sebastián Elcano](https://www.memoriachilena.gob.cl/602/w3-article-95058.html). Elcano no está afiliado, patrocinado ni respaldado por MinIO, Inc. MinIO es una marca de MinIO, Inc.

## Funcionalidades

- Crear, editar, probar y alternar perfiles de conexión.
- Guardar las credenciales cifradas para el usuario actual de Windows.
- Explorar buckets y carpetas virtuales, con navegación por páginas, caché y precarga gradual de carpetas.
- Filtrar y ordenar los archivos de la página actual.
- Subir archivos con progreso, cancelación y carga multipart para archivos grandes.
- Descargar archivos por streaming, descargar carpetas como ZIP y eliminar archivos o carpetas desde su menú contextual.
- Copiar y mover selecciones de archivos y carpetas completas dentro de la misma conexión, incluso entre buckets, con selector de destino y atajos de copiar, cortar y pegar.
- Consultar Parquet y CSV remotos o locales con SQL, vista previa y autocompletado de columnas.
- Abrir TXT como texto y reutilizar vistas recientes mediante una caché limitada en memoria.
- Alternar entre tema claro y oscuro, con la preferencia guardada en el equipo.

## Licencia y dependencias

El código propio de Elcano se distribuye bajo [MIT](LICENSE). Las bibliotecas
de terceros conservan sus propias licencias y avisos, incluidos en
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) y en [licenses/](licenses/README.md).
Conserva esos documentos al distribuir la carpeta portable completa.

## Requisitos para usar la aplicación

| Requisito | Detalle |
| --- | --- |
| Sistema operativo | Windows con entorno de escritorio y compatible con .NET 10. Se recomienda Windows 11. Consulta las [versiones de Windows compatibles](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md#windows). |
| Arquitectura | La distribución actual es **Windows x64**, para procesadores Intel o AMD de 64 bits. |
| Conectividad | Acceso de red al endpoint S3 del servidor MinIO, mediante red local, Internet o una VPN según su ubicación. |
| Credenciales | Access key y secret key con permisos sobre los buckets y archivos que se utilizarán. |
| Almacenamiento | Espacio para la carpeta de la aplicación y los archivos que se descarguen. |

La distribución portable incluye el runtime de .NET, DuckDB y la extensión de lectura remota. No requiere instalar el SDK de .NET, Python, Docker ni un servidor de base de datos para usarla.

La memoria necesaria depende de los archivos consultados. La vista previa limita los resultados, pero no se ha establecido un requisito mínimo de RAM mediante pruebas en distintos equipos.

## Ejecutar la aplicación portable

1. Obtén la carpeta **Elcano-win-x64**, generada mediante los pasos de publicación de este README.
2. Si se distribuye como ZIP, extrae todo su contenido en una carpeta del equipo.
3. Mantén juntos **Elcano.exe**, las DLL, la carpeta **extensions**, **LICENSE**, **THIRD-PARTY-NOTICES.md** y la carpeta **licenses**.
4. Abre **Elcano.exe**.

Debes copiar la carpeta completa, no únicamente el ejecutable. La distribución actual es portable y no incluye un instalador ni actualización automática.

## Configurar una conexión a MinIO

Solicita al administrador del servidor estos datos:

| Campo | Qué introducir |
| --- | --- |
| Nombre | Un nombre para identificar la conexión. |
| Endpoint S3 | La dirección completa de la API, por ejemplo **https://minio.ejemplo.com**. Puede incluir un puerto si el servidor lo requiere. |
| Región | La región configurada en el servidor. Usa **us-east-1** únicamente si corresponde a esa instalación. |
| Access key | La clave de acceso del usuario o cuenta de servicio. |
| Secret key | El secreto asociado a la clave de acceso. |
| Bucket fijo | Opcional. Indica un bucket si las credenciales no permiten listar todos los buckets. |

Para crear el perfil:

1. Pulsa **+** en el área de conexiones de la esquina superior derecha.
2. Completa los datos del servidor.
3. Pulsa **Probar conexión**.
4. Pulsa **Guardar**.
5. Selecciona el perfil en el desplegable y pulsa **Conectar**.
6. Elige un bucket para explorar sus archivos.

Utiliza el endpoint de la **API S3**, que puede ser diferente de la dirección de la consola web de MinIO. Incluye el esquema HTTP o HTTPS y el servidor, sin añadir el nombre del bucket ni rutas de archivos.

Para HTTPS, el certificado debe ser válido y de confianza en el equipo. Si se utiliza una autoridad de certificación privada, sigue las instrucciones de tu organización para instalar su certificado.

## Uso básico

- **Carpetas:** haz doble clic para entrar, utiliza **↑** para subir o pulsa un segmento de la ruta para volver a ese nivel. En rutas profundas, **…** abre un menú con todos los antecesores; los últimos niveles permanecen visibles. La ruta completa situada debajo se puede seleccionar y copiar. Un indicador giratorio aparece mientras se carga el explorador.
- **Actualizar:** pulsa el icono de flecha circular junto al desplegable del bucket para recargar la carpeta actual.
- **Filtrar:** busca nombres entre los elementos de la página actual.
- **Anterior / Siguiente:** cambia de página, de hasta 200 elementos cada una. El pie del explorador muestra **Página X de Y** y el total de archivos y subcarpetas del nivel actual. El recuento se hace en segundo plano, sin recorrer el contenido de las subcarpetas; si no está disponible se conserva la navegación por páginas. Pulsa **Actualizar** para renovar los totales.
- **Subir:** pulsa el icono de flecha hacia arriba junto a la ruta de la carpeta, selecciona archivos y confirma la carga. Si existe una clave con el mismo nombre, su contenido actual se reemplaza.
- **Descargar:** haz clic secundario sobre un archivo y elige **Descargar archivo**. En una carpeta, **Descargar carpeta (ZIP)** incluye sus archivos, subcarpetas y carpetas vacías. Selecciona dónde guardar el resultado.
- **Eliminar:** haz clic secundario y elige **Eliminar archivo** o **Eliminar carpeta y su contenido**. La aplicación pide confirmación e indica la conexión y la ruta completa. Para carpetas, cuenta primero los archivos que se eliminarán, incluidas las subcarpetas.
- **Ver un archivo:** haz doble clic sobre un Parquet, CSV o TXT, o selecciónalo y pulsa **Enter**. Un indicador giratorio aparece mientras se abre.
- **Abrir archivo local:** visualiza un Parquet, CSV o TXT del equipo sin conectarte a un servidor.
- **Tema:** pulsa la luna para activar el modo oscuro o el sol para volver al modo claro.

Las conexiones se seleccionan en el desplegable de la esquina superior derecha; el menú **⋯** permite editar o quitar el perfil seleccionado. El estado **Conectado / Sin conexión** aparece abajo a la derecha: **Sin conexión** se muestra en rojo. El explorador ocupa el panel izquierdo y el visor muestra los datos en el área central.

Para cambiar de servidor, selecciona otro perfil y pulsa **Conectar**. Si se crean nuevos buckets después de conectar, pulsa de nuevo **Conectar** para actualizar la lista.

Las operaciones de carpetas preparan un inventario temporal de claves que se elimina al terminar. La descarga transmite el contenido al ZIP sin cargar los archivos completos en memoria; el archivo de destino se reemplaza solo cuando termina correctamente. Al cancelar o fallar se elimina el ZIP parcial. Los nombres incompatibles con Windows y las colisiones de mayúsculas se rechazan para evitar perder archivos al extraerlos.

La eliminación de carpetas trabaja por lotes y puede cancelarse. Los objetos ya eliminados no se restauran al cancelar o ante un error; el explorador intenta actualizarse al terminar. Se eliminan las claves visibles: en buckets con versionado no se purga el historial. Estas acciones requieren seleccionar una carpeta concreta y no admiten la raíz completa del bucket.

La descarga individual de archivos usa peticiones de hasta **8 MiB** y un buffer
de **64 KiB**, sin cargar el archivo completo en memoria. Si una lectura HTTP se
interrumpe, reanuda desde el último byte guardado, con hasta **tres reintentos por
bloque**. Cada respuesta debe respetar el rango, tamaño y ETag del objeto; si
hay identificador de versión también se comprueba. El destino solo se reemplaza
cuando la descarga termina íntegra. Al cancelar se elimina el temporal; una
descarga nueva comienza desde cero. La interfaz muestra los bytes descargados
sobre el tamaño total. Esta recuperación se aplica a **Descargar archivo**;
la descarga de carpetas ZIP continúa usando su flujo independiente.

## Copiar y mover archivos o carpetas

1. Selecciona uno o varios elementos en el explorador con **Ctrl+clic** o **Shift+clic**. **Ctrl+A** selecciona los elementos visibles de la página actual.
2. Con clic secundario, elige **Copiar a…** o **Mover a…**.
3. Elige el bucket y la carpeta de destino. Haz doble clic para entrar en carpetas, usa **↑** para subir y **Más carpetas** para continuar un listado grande. Puedes escribir una ruta nueva y dejarla vacía para usar la raíz del bucket.
4. Si necesitas sobrescribir archivos, activa **Reemplazar archivos si ya existen**. Sin esa opción, un conflicto detiene la preparación antes de copiar o eliminar objetos.
5. Pulsa **Continuar**, revisa el origen, el destino, el tamaño y los reemplazos previstos y confirma.

También puedes usar **Copiar / Ctrl+C** o **Cortar / Ctrl+X**, navegar al destino y pulsar **Pegar / Ctrl+V**. La banda del explorador recuerda la selección pendiente; **…** abre el selector de destino y las opciones de reemplazo, y **× / Esc** la descarta. **Cortar** prepara la selección y conserva los originales hasta confirmar el movimiento. Esta selección interna permite cambiar de bucket y se limpia al cambiar de conexión o reconectar. Los atajos solo se aplican al explorador; en el visor **Ctrl+C** continúa copiando texto o celdas.

Los elementos conservan sus nombres y subcarpetas. Por ejemplo, copiar `ventas/2026/` a `archivo/` genera `archivo/2026/`. Se conservan los marcadores de carpetas vacías y los metadatos y etiquetas de los archivos. Los marcadores vacíos ya existentes en destino se reutilizan. Para descargar o eliminar desde el menú actual, selecciona un solo elemento.

La copia se realiza dentro del servidor, con memoria del cliente acotada y sin descargar el contenido al PC. Los archivos grandes se copian por partes. El inventario y las confirmaciones de copia se guardan temporalmente en disco y se eliminan al terminar. Hay progreso, cancelación y actualización de las cachés y listados afectados.

Al **mover**, primero se copian y verifican todos los objetos inventariados y luego se retiran los originales exactos. Una copia fallida impide iniciar esa fase de eliminación. Si cancelas durante la eliminación o hay un fallo, las copias y eliminaciones ya completadas se conservan; una petición en curso puede terminar después de cancelar. Revisa el resultado antes de reintentar. En buckets con versionado, se elimina la clave visible y se conserva el historial según la política del servidor.

**Mover no es atómico:** evita modificar el origen y el destino desde otros clientes durante la operación. Se envían condiciones por ETag y se revisan versión y tamaño, pero su cumplimiento depende del servidor; algunas versiones de MinIO Community han ignorado condiciones de eliminación. No se promete una transacción ni un bloqueo entre clientes. El destino debe estar en la misma conexión; no se admiten transferencias entre servidores diferentes ni carpetas solapadas con el origen. Consulta el [diseño y las fuentes técnicas](docs/object-transfers.md).

## Visualización de archivos

La apertura inicial muestra hasta **200 filas**, las primeras **12 columnas** y **512 caracteres por celda**, para reducir la lectura de archivos anchos. Puedes ampliar la selección hasta **64 columnas** con **Columnas**. Las consultas ejecutadas manualmente muestran hasta 64 columnas. La pestaña **Esquema** conserva todos los nombres y tipos originales, incluso si el archivo no contiene filas.

El encabezado indica cuántas columnas del resultado se están mostrando y avisa si hay filas o celdas recortadas. **Columnas** permite buscar y elegir entre 1 y 64 columnas, incluidas las posteriores a las primeras 64. Para cambiar la selección después de editar SQL, ejecuta primero la consulta. **Restablecer** vuelve a la selección inicial.

Los encabezados conservan literalmente los guiones, guiones bajos y otros caracteres de los nombres. Al pulsar un encabezado se ordenan **solo las filas de la vista previa**, respetando el tipo numérico o de fecha; para ordenar el archivo completo utiliza **ORDER BY**. Los valores nulos aparecen como **NULL** en cursiva y se distinguen de una cadena vacía.

El encabezado del visor muestra la ruta completa del archivo abierto, que se puede seleccionar y copiar. En **Datos** y **Esquema** puedes seleccionar varias celdas y usar **Ctrl+C**. Haz doble clic o pulsa **F2** para seleccionar texto dentro de una celda; el contenido continúa siendo de solo lectura. TXT también permite seleccionar y copiar su texto.

Las tablas reutilizan las celdas visibles y crean el control de selección de texto solo cuando lo necesitas. Al arrastrar el deslizador de una barra de desplazamiento, el contenido se actualiza al soltarlo. Esto reduce el trabajo de dibujo sin añadir una caché de imágenes o de archivos completos.

Los CSV se leen como tablas UTF-8, con detección automática de separador, cabecera y tipos. Se admiten valores entre comillas y campos con saltos de línea. La detección de tipos utiliza una muestra de 2048 filas y cada línea CSV se limita a 1 MiB; archivos con tipos inconsistentes o formatos ambiguos pueden necesitar normalización antes de abrirlos.

Los TXT se muestran como texto de solo lectura, conservando saltos de línea y tabulaciones. La lectura utiliza UTF-8 y detecta BOM para otras codificaciones como UTF-16. Se muestran hasta **131 072 caracteres** y se indica cuando la vista es parcial. TXT no utiliza el editor SQL.

### Caché de vistas

Las vistas abiertas se reutilizan al volver al mismo archivo, conservando la consulta y el último resultado. La caché está en memoria, con un presupuesto estimado de **16 MiB** y un máximo de **12 vistas**; se descartan primero las menos recientes. No conserva copias completas de los archivos ni permanece al cerrar la aplicación.

Se vacía al pulsar **Actualizar**, reconectar, cambiar de conexión o bucket, y al iniciar una subida o eliminación. Navegar por carpetas o páginas conserva la caché. Para recoger cambios realizados desde otro cliente, pulsa **Actualizar**. Los archivos locales también se identifican por su tamaño y fecha de modificación.

### Caché del explorador y precarga

Los listados de carpetas, las páginas visitadas y sus recuentos se reutilizan al volver a ellos. Esta caché independiente vive en memoria, con un presupuesto estimado de **8 MiB** y un máximo de **128 entradas**; se descartan primero las menos recientes.

Después de cargar la raíz o una carpeta, el cliente precarga gradualmente la primera página de sus subcarpetas y continúa por las que va descubriendo. Hace una sola petición de precarga a la vez, esperando **dos segundos** antes de cada petición, hasta un máximo de **64 carpetas por renovación de la caché**. No descarga archivos ni recorre las páginas adicionales de cada carpeta. La precarga se pausa al navegar, abrir archivos o realizar otras operaciones, y se reanuda cuando el cliente queda libre. Los fallos de una precarga no interrumpen el trabajo.

Ambas cachés se vacían al actualizar, reconectar, cambiar de conexión o bucket, o iniciar una subida o eliminación. Al cerrar la ventana se detiene la precarga. Para ver cambios hechos desde otro cliente, pulsa **Actualizar**.

Junto al bucket se muestra la hora de actualización del listado y la indicación **Caché** cuando se reutiliza desde memoria. La casilla **Precarga** permite activar o desactivar las peticiones especulativas; la preferencia queda guardada. Al volver a una carpeta se recuperan su página, filtro, selección y posición de desplazamiento. Las carpetas nuevas empiezan sin filtro; **×** limpia el filtro actual y el mensaje **Sin coincidencias** distingue una búsqueda sin resultados de una carpeta vacía.

### Consultas SQL

Al abrir un Parquet o CSV, el editor permite consultarlo como la tabla **archivo**:

~~~sql
SELECT *
FROM archivo
LIMIT 100
~~~

Puedes seleccionar columnas, filtrar con **WHERE**, ordenar, agrupar y utilizar CTE con **WITH**. Las consultas trabajan sobre el archivo completo; la tabla de resultados muestra como máximo 200 filas.

- Pulsa **Ejecutar** o **Ctrl+Enter** para actualizar los resultados.
- El editor empieza con una sola línea. Arrastra el tirador situado debajo del input para aumentar o reducir su altura.
- El editor colorea palabras SQL, nombres entre comillas, funciones, números, cadenas y comentarios, con colores adaptados al tema claro u oscuro. Conserva los atajos de selección, copia y deshacer.
- Activa **Vista previa automática** para ejecutar al dejar de escribir durante aproximadamente un segundo.
- Escribe parte de un nombre o pulsa **Ctrl+Espacio** para ver columnas, tipos y palabras SQL. Usa las flechas para elegir y **Tab** o **Enter** para insertar; **Esc** cierra las sugerencias.
- Pulsa **Restablecer** para volver a la consulta inicial.

Se admite una consulta **SELECT** o **WITH** a la vez. La apertura y las consultas tienen un plazo total de **cinco minutos** y pueden interrumpirse con **Cancelar**. La lectura HTTP de Parquet y CSV admite hasta **120 segundos por petición**, dentro del plazo total. Si hay un error SQL, se muestra debajo del editor y se conserva el último resultado válido. El esquema y el autocompletado siguen mostrando las columnas originales del archivo. El alias **parquet** continúa disponible por compatibilidad con consultas anteriores.

DuckDB se ejecuta integrado y las consultas se realizan en segundo plano. La extensión **httpfs** permite leer archivos remotos sin importarlos previamente a una base de datos.

DuckDB utiliza dos hilos y un presupuesto de buffer de 256 MB. Ese presupuesto no limita toda la memoria de la aplicación. La cantidad de datos leídos depende de la estructura del Parquet; el límite de filas no garantiza una cantidad fija de bytes transferidos.

La apertura rápida de Parquet evita la precarga de bloques completos de columnas y reutiliza metadatos durante la operación. Las consultas manuales conservan la precarga para los escaneos más amplios. No se mantiene una conexión nativa ni una caché de datos del archivo entre consultas; la caché de vistas descrita arriba sigue disponible. Consulta las [mediciones y decisiones de rendimiento](docs/preview-performance.md).

Los valores de las tablas se presentan como texto. Para claves remotas de Parquet o CSV que contengan asteriscos, interrogaciones o corchetes, descarga el archivo y utiliza **Abrir archivo local**.

La distribución publicada incluye **httpfs**. Al ejecutar desde el código fuente sin una copia preparada de la extensión, la primera lectura remota necesitará Internet para descargarla.

## Compilar y ejecutar desde el código fuente

Requisitos adicionales de desarrollo:

- [SDK de .NET 10 para Windows x64](https://dotnet.microsoft.com/download/dotnet/10.0). Instalar únicamente el runtime no permite compilar.
- PowerShell para ejecutar los scripts.
- Internet para restaurar las dependencias de NuGet y preparar la extensión **httpfs**.
- Una copia del repositorio, obtenida mediante Git o descargada como ZIP.

Abre PowerShell en la carpeta que contiene **Elcano.slnx** y comprueba que aparece un SDK **10.0.x**:

~~~powershell
dotnet --list-sdks
~~~

Para compilar y abrir la aplicación:

~~~powershell
.\scripts\run.ps1
~~~

También puedes abrir la solución en un entorno de desarrollo compatible con .NET 10 y WPF.

## Generar una distribución para otro PC Windows

Desde la raíz del repositorio:

~~~powershell
.\scripts\publish.ps1
~~~

El script prepara **httpfs** y genera la distribución autocontenida en:

~~~text
artifacts/Elcano-win-x64/
~~~

Copia **toda esa carpeta** al otro equipo o comprímela como ZIP. El usuario final abre **Elcano.exe** y configura sus propias conexiones; no necesita instalar .NET por separado.

El script también genera **artifacts/Elcano-win-x64.zip** y su suma **SHA-256**. Para una versión concreta puedes usar `-PackageVersion 0.3.1` y para otra carpeta de salida `-OutputDirectory artifacts/Elcano-0.3.1-win-x64`. Si la publicación está abierta, utiliza otra carpeta o cierra esa instancia antes de actualizarla.

Antes de generar el ZIP, comprueba las versiones revisadas, las sumas de los
binarios nativos y la presencia e integridad de las licencias. Si una dependencia
cambia, actualiza sus avisos y el inventario siguiendo [licenses/README.md](licenses/README.md).
El runtime autocontenido está fijado en .NET 10.0.13 para mantener el paquete
coherente con los documentos revisados.

La publicación actual está dirigida a Windows x64. No se generan paquetes para Windows de 32 bits ni una compilación nativa ARM64.

## Scripts y estructura del proyecto

| Ruta | Contenido |
| --- | --- |
| src/Elcano.App/ | Ventanas WPF y estado de la interfaz. |
| src/Elcano.Core/ | Perfiles, cifrado, operaciones S3, caché y lectura de archivos. |
| tests/Elcano.Smoke/ | Comprobaciones del cliente. |
| tools/Elcano.Samples/ | Utilidad opcional para generar datos sintéticos. |
| scripts/ | Atajos de desarrollo, pruebas y publicación. |

Comandos principales:

~~~powershell
# Compilar y abrir la aplicación
.\scripts\run.ps1

# Generar la distribución portable
.\scripts\publish.ps1

# Ejecutar las comprobaciones locales
.\scripts\test.ps1

# Ejecutar las regresiones de interfaz WPF y generar capturas de ambos temas
.\scripts\test.ps1 -Ui

# Probar operaciones de carpetas contra un servidor S3 simulado local
.\scripts\test.ps1 -FolderProtocol
~~~

Los scripts guardan sus herramientas y cachés en **.local/**, excluido de Git. No son necesarios para usar la aplicación portable. Consulta [scripts/README.md](scripts/README.md) para conocer las utilidades adicionales.

## Configuración y credenciales

Al abrir Elcano, se copian automáticamente las conexiones, el tema y la preferencia de precarga de **%LOCALAPPDATA%\MinioDesk** cuando el archivo correspondiente aún no existe en **%LOCALAPPDATA%\Elcano**. Los originales se conservan y la configuración ya existente de Elcano tiene prioridad. Las credenciales siguen cifradas para el mismo usuario de Windows; no se copian los diagnósticos ni la caché de extensiones.

Los perfiles se guardan en:

~~~text
%LOCALAPPDATA%\Elcano\connections.json
~~~

Los nombres, endpoints, región y bucket se guardan como metadatos. Las claves de acceso se cifran con DPAPI para el usuario actual de Windows. Cada usuario o equipo debe configurar sus propias credenciales; copiar ese archivo no constituye un método de migración de secretos.

Las extensiones descargadas durante la ejecución se guardan en **%LOCALAPPDATA%\Elcano\extensions**. Si se incluye **extensions/httpfs.duckdb_extension** junto al ejecutable, se utiliza esa copia.

La preferencia de tema claro u oscuro se guarda en **%LOCALAPPDATA%\Elcano\appearance.json**.

La preferencia de precarga se guarda en **%LOCALAPPDATA%\Elcano\preferences.json**. Los diagnósticos se guardan en **%LOCALAPPDATA%\Elcano\logs** y rotan al superar aproximadamente 1 MiB, conservando un archivo anterior. Registran referencia, fecha, tipo de excepción, código S3 y nombres de métodos; omiten mensajes de excepción, valores de parámetros, SQL, URLs y credenciales. **Copiar diagnóstico** permite compartir esos detalles para investigar un error.

## Integración continua

El flujo de GitHub Actions en `.github/workflows/windows.yml` compila en Windows, comprueba las dependencias bloqueadas, ejecuta las pruebas locales, del protocolo S3 y de WPF, y genera el ZIP portable con su SHA-256. El ZIP y las capturas se pueden descargar como artefactos de la ejecución. Las pruebas de interfaz están en `tests/Elcano.UiTests/` y no necesitan credenciales ni Docker. El flujo no publica releases automáticamente.

## Solución de problemas

| Problema | Qué comprobar |
| --- | --- |
| La aplicación no abre | Compatibilidad del sistema, arquitectura x64 y extracción de la distribución completa. |
| No se encuentra un SDK al compilar | Instala el SDK de .NET 10 y abre una nueva ventana de PowerShell. |
| No conecta al servidor | Endpoint S3, puerto, acceso a la red o VPN. |
| Acceso denegado | Credenciales y permisos. Si el acceso está limitado, configura **Bucket fijo**. |
| Error de certificado | Nombre del servidor y confianza en la autoridad que emitió el certificado. |
| No se puede visualizar un Parquet remoto | Permisos de lectura y presencia de **httpfs**. Si necesita descargarse, comprueba el acceso a Internet. |
| No aparecen archivos al filtrar | El filtro solo se aplica a la página actual. Borra el filtro o cambia de página. |
