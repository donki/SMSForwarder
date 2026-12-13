# Changelog

Todos los cambios notables de este proyecto serán documentados en este archivo.

El formato está basado en [Keep a Changelog](https://keepachangelog.com/es-ES/1.0.0/),
y este proyecto adhiere al [Versionado Semántico](https://semver.org/lang/es/).

## [2026.12.13.00] - 2026-12-13

### Cambiado
- **Código DEX reducido con R8** (aviso de Google Play del 2026-12-10: más de 10 MB de DEX sin
  optimizar, plazo 15-2-2027): `AndroidLinkTool=r8` en Release y reglas propias en
  `Platforms/Android/proguard.cfg`. El DEX pasa de 14,9 MB a 8,63 MB.
- **Pantalla en horizontal**: fuera el `ScreenOrientation.Portrait` de la actividad (aviso de Play
  sobre orientación bloqueada en pantallas grandes).
- **Sin atributos de barra de sistema obsoletos**: fuera `android:statusBarColor` de los estilos
  (Android 15 los ignora con edge-to-edge).
- El paquete lleva también 32 bits (`armeabi-v7a`), para los móviles con Android de 32 bits.

Probada en un móvil real con Android 16, en vertical y horizontal (buzón, nuevo mensaje, menú,
configuración, diagnósticos): sin cierres.

## [2026.12.06.00] - 2026-12-06

### 🐛 Corregido
- **Dos avisos iguales por SMS sin ser la app predeterminada** (ids 2000 y 2001, con la app
  abierta). Causa: el receptor de `SMS_RECEIVED` estaba en el manifiesto y, además, la actividad
  registraba otro igual al conceder los permisos; los dos veían el mismo SMS y el filtro de
  duplicados solo estaba en el reenvío. Fuera el registro de la actividad (el del manifiesto basta) y
  el SMS repetido en 5 s ya no avisa ni se reenvía (`IncomingSms.OnReceived`).
- **El buzón no cargaba tras rechazar el rol** hasta pulsar Actualizar: se abría a la vez que el
  arranque, pedía su permiso mientras salían los diálogos de notificaciones y SMS, se quedaba sin él
  y enseñaba «No messages». Ahora recarga en cuanto el arranque consigue los permisos
  (`StartupFlow.SmsPermissionsGranted`), y una carga pedida mientras otra está en curso se hace al
  acabar esa (antes se perdía).
- **Con la letra grande, un número de 12 cifras con prefijo se partía en dos líneas** en las
  tarjetas del buzón (la última cifra bajaba sola): compartía fila con la fecha. Ahora el remitente
  va solo en su fila, a todo el ancho, y la fecha junto al texto del mensaje.
- **Diagnósticos › Batería › Sí no abría nada.** Pedía directamente que la app dejara de
  optimizarse (`ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS`), lo que exige el permiso
  `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS`, que Play restringe y la app no declara: sin él, Ajustes se
  cierra al instante. Ahora abre la lista de optimización de batería del sistema (o la ficha de la
  app si el fabricante no la tiene). Visto en un Vivo con Android 16.

### 🧪 Pruebas
- 270 pruebas (antes 266); cobertura de toda la app **90,8 %** (2726 de 3003 líneas ejecutables).


### 🧪 Pruebas (cobertura, en el repo desde el 2026-11-25)
- **Cobertura de toda la app del 68,7 al 90,3 %** (2711 de 3002 líneas ejecutables, medida común
  de la constitución General §8.6) con **266 pruebas** (antes 152). Lo que hacía el código de
  Android sin depender de él pasa a `Services/` con sus pruebas: el reenvío (duplicados, destinos,
  reglas, envío a cada número), los receptores de SMS (juntar los trozos; guardar, avisar y
  reenviar por separado), el proveedor de SMS, el rol de app predeterminada, el orden de lo que se
  pide al arrancar, la redacción que llega de otras apps, la respuesta rápida a una llamada, el
  selector de contactos, el aviso de SMS nuevo y los ajustes de inicio automático y batería de cada
  fabricante. En `Platforms/Android` quedan solo las llamadas a Android. El reenvío hace lo mismo
  que antes.
- `SMSForwarder.Tests/cobertura.ps1` usa el script común `Mobile/Shared/cobertura-app.py`
  (`-Detalle` para las cifras de cada fichero).

### 🔄 Cambiado
- El fabricante del teléfono se compara sin depender del idioma del sistema (con el turco,
  «XIAOMI» en minúsculas no daba «xiaomi»); Diagnósticos lo lee del mismo sitio que los ajustes.
- Fuera la clase de permiso `BroadCastSms`, que no usaba nadie.

## [2026.11.16.1] - 2026-11-16

### 🐛 Corregido
- **La pestaña «Enviados» ya no queda cortada** con la letra grande. Las dos bandejas ocupan
  ahora toda la fila a partes iguales y en una sola línea; si aun así la palabra no cabe, la
  letra de las dos pestañas se reduce lo justo, sin partirla ni recortarla.

### 🔄 Cambiado
- **Seleccionar y Actualizar pasan a la barra superior** del buzón, como iconos, para dejar la
  fila de las bandejas para ellas solas.

## [2026.11.16.0] - 2026-11-16

### 🐛 Corregido
- **Las pestañas del buzón ya no parten la palabra** («Entra/da», «Envia/dos») con la letra del
  sistema en grande. Cada pestaña va en una sola línea y a su ancho natural; si las dos no caben,
  la tira se desplaza en horizontal en vez de cortar o partir la palabra.

## [2026.11.12.0] - 2026-11-12

### 🐛 Corregido
- **Responder o reenviar desde un mensaje ya no da «Ambiguous routes matched».** Al enviar (o
  cancelar) desde la redacción abierta desde el detalle de un mensaje, la vuelta al buzón fallaba
  porque Mensajes, Diagnósticos y Acerca de estaban registradas dos veces como ruta.
- **Ya no dice «no se pudo enviar» cuando el SMS sí ha salido**: si algo falla al volver después de
  enviar, solo se avisa de que se ha enviado.
- **La casilla del mensaje crece al escribir** en vez de quedarse en una sola línea; si el texto ya
  no cabe, se desplaza.
- **«Cancelar» ya no se parte en dos líneas** («Canc / el») con la letra grande.

## [2026.11.10.0] - 2026-11-10

### 🐛 Corregido
- **La redacción ya no se queda atascada.** Si se abrían dos redacciones una encima de otra (doble
  toque en «Reenviar» o «Nuevo mensaje», o un «enviar SMS» desde otra app con la redacción ya
  abierta), ni atrás ni nada sacaba de ahí: solo quedaba enviar el mensaje. Ahora se ignora el
  segundo toque y la petición de otra app rellena la redacción que ya estaba abierta.
- **Se puede salir de un reenvío sin mandarlo.** La pantalla de redacción tiene ahora un botón
  **Cancelar** junto a «Enviar»: al reenviar o responder se llegaba con el destinatario y el texto ya
  puestos y parecía que la única salida fuera enviarlo.
- **Atrás cierra los selectores** («Reenviar a…», «Reenvío automático»…) en lugar de salir de la
  pantalla dejándolos a medias.
- **La flecha de atrás se ve en el tema oscuro**: era índigo sobre la barra azul oscuro.

## [2026.10.15.0] - 2026-10-15

### ✨ Añadido
- **Elegir un contacto de la agenda al reenviar.** En el detalle de un mensaje, «Reenviar» y
  «Reenvío automático» ofrecen ahora **Contactos** junto a los números ya configurados: se abre el
  selector del sistema (sin permiso de contactos) y el número elegido se usa sin espacios, guiones
  ni paréntesis. Antes solo se podía elegir un número ya configurado o escribirlo a mano.
  «Reenviar» enseña la lista también cuando aún no hay números configurados.

## [2026.10.02.0] - 2026-10-02

### 🐛 Corregido
- **Los botones de idioma de «Acerca de» cambian por fin el idioma de la app.** Esa pantalla
  guardaba su propio idioma aparte: los botones solo cambiaban sus textos y el resto de la app
  seguía en el otro idioma (y al volver a entrar, Acerca de podía salir en un idioma distinto del
  resto). Ahora usan el mismo idioma que Configuración. / *The About language buttons now change the
  language of the whole app, not just the About texts.*

### 🔧 Cambiado
- **Android 7.0 como mínimo** (antes 5.0): Google Play ya no acepta paquetes con un mínimo inferior a
  la API 24. / *Minimum Android version raised to 7.0, required by Google Play.*
- Código muerto fuera: la pantalla de bienvenida (`SplashPage`), a la que ya no se llegaba, y
  `AutostartHelper`, que no se llamaba desde ningún sitio.
- Lo que las pantallas piden al dispositivo (diálogos, permisos, portapapeles, navegador, correo,
  navegación, atrás) pasa por `Services/AppPlatform.cs`, para poder probarlo. La app hace lo mismo.

### 🧪 Pruebas
- El banco pasa de 90 a 135 pruebas y recorre ya todas las pantallas con su XAML real
  (Configuración, buzón, mensaje, redactar, filtros de un número, Diagnósticos con sus permisos,
  Acerca de y el botón de atrás del menú). Cobertura sobre toda la app: **72,4 %** (antes 16,9 % con
  el recuento anterior). No llega al 90 %: lo que falta es el código de Android (buzón del sistema,
  receptores de SMS, permisos), con el plan en el fichero de tareas.

## [2026.09.30.0] - 2026-09-30

### 🐛 Corregido
- **Ya no se quedan sin reenviar mensajes normales que llevan «de:» o «from:» al principio.** Para
  no reenviar reenvíos, bastaba con que «De:», «From:», «Reenviado:»… aparecieran en los 30
  primeros caracteres: «Compra de: 23,00 EUR en…» o «Código de: acceso…» se tomaban por un reenvío y
  no salían. Ahora ese encabezado tiene que ir al principio del mensaje. / *Messages such as
  "Purchase of: …" containing "de:"/"from:" near the start are forwarded again.*
- **Los remitentes con nombre casan sin mirar mayúsculas.** Un filtro «bbva» no dejaba pasar los
  SMS de «BBVA». / *Named senders now match regardless of case.*

### 🧪 Pruebas
- Proyecto `SMSForwarder.Tests` (xUnit): filtros por número y por palabra, formato del reenvío,
  bucles y duplicados, guardado de destinos, idiomas y registro. Las reglas del reenvío salen del
  receptor de Android a `Services/ForwardingRules.cs` para poder probarlas.

## [2026.09.27.0] - 2026-09-27

### 🐛 Corregido
- **Diagnósticos, en el idioma de la app.** La pantalla estaba escrita a mano en castellano (con el
  móvil en inglés salía todo en castellano) y el estado de los permisos salía en inglés
  («Granted» / «Denied»). Ahora todo va por los recursos de idioma, en castellano o en inglés,
  «Concedido» / «Denegado» incluidos, y también los diálogos de permisos, batería e inicio
  automático. / *Diagnostics now follows the app language, permission status included.*
- **El bloque «Información» de Configuración** salía titulado «Configuración» / «Settings»; ahora
  «Información» / «Information».
- **Botón de atrás** (constitución Mobile §7): la app se ocultaba desde cualquier pantalla. Ahora
  atrás cierra primero el menú lateral o la selección múltiple, vuelve a la pantalla anterior y, desde
  Configuración, Diagnósticos o Acerca de, al buzón; solo en el buzón oculta la app. Con Android 16
  el «atrás predictivo» queda desactivado para que el botón llegue a la app. / *Back now goes to the
  previous screen; only the inbox hides the app.*
- **«Ver el estado de los permisos» y «Configurar todos los permisos» no hacían nada**: el aviso se
  pedía sobre el Shell, donde el diálogo no se puede mostrar, y se quedaba esperando. Ahora sale
  sobre la pantalla visible. / *The permission status and setup buttons now show their dialogs.*

### ✨ Añadido
- **Gestor global de excepciones** (constitución General §6.12, pieza común
  `Mobile/Shared/CrashGuard.cs`): un error inesperado ya no cierra la app; se registra con su traza
  en `crash.log` y se avisa en el idioma de la app. / *An unexpected error no longer closes the app:
  it is logged and the user is told in their language.*

### 📝 Documentación
- README al día: ya no dice que se borra deslizando ni que pide acceso a Contactos.

## [2026.09.24.1] - 2026-09-24

### 🐛 Corregido
- **El permiso de SMS salía a la vez que el diálogo de app predeterminada.** El buzón es la primera
  pantalla y pedía el permiso al aparecer, en paralelo con la actividad; probado en el Xiaomi, los
  dos diálogos quedaban uno encima del otro. Ahora el buzón y la redacción esperan a que se cierre
  el del rol (`Services/DefaultRolePrompt.cs`) antes de pedir nada.

## [2026.09.24.0] - 2026-09-24

### 🐛 Corregido
- **Play rechazó la 2026.09.23.8** («Unable to trigger default handler prompt prior to runtime
  permissions»): al abrir la app se pedían las notificaciones y los SMS antes de ofrecer ser la app
  de SMS predeterminada, que solo salía desde el buzón. Ahora el diálogo del rol va lo primero al
  arrancar y los permisos, después; siendo la predeterminada, Android ya concede los de SMS sin
  preguntar.

## [2026.09.23.8] - 2026-09-23

### 🔄 Cambiado
- **Iconos planos en toda la aplicación.** Fuera los emoji: ahora son dibujos de línea en SVG
  (24×24, trazo 1,8, un solo color) guardados en `Resources/Images/ic_*.svg`, como en el resto del
  catálogo, con la variante blanca (`_w`) para los botones rellenos y la roja para borrar. Los emoji
  cambiaban de dibujo según el teléfono, no seguían el tema y se cortaban con la letra del sistema en
  grande. Queda escrito en la constitución ([General §6.2](https://github.com/donki/constitution)).
- **Las pestañas del buzón**, con su icono y una palabra corta («Entrada» / «Enviados»): con la letra
  grande, «Recibidos» se partía por la mitad.
- **La fecha de la lista es corta** (la hora si el SMS es de hoy, el día si no). La larga ocupaba
  media fila y dejaba el remitente en «+…»; ahora el número se ve entero, partiendo en dos líneas si
  hace falta.

### 🐛 Corregido
- **Textos cortados con la letra del sistema en grande.** Los botones ya no tienen altura fija: su
  texto parte de línea y el botón crece (estilos comunes). En Diagnósticos se cortaban «Verificar
  estado de permisos» y «Configurar todos los permisos», y en Configuración «Agregar número».
- **Iconos invisibles**: en los botones rellenos el icono iba del mismo índigo que el fondo (la lupa
  de Diagnósticos no se veía); ahora esos botones llevan la variante blanca.
- El resumen de cada número de destino ya no se corta a media palabra.

## [2026.09.23.1] - 2026-09-23

### 🔄 Cambiado
- **Un solo juego de iconos.** Convivían símbolos de texto finos (`↻`, `⧉`, `☎`, `✎`, `＋`, `✖️`) con
  emoji de colores; ahora todos los botones usan la misma familia y cada acción tiene su icono:
  añadir ➕, contactos 👥, actualizar 🔄, seleccionar ☑️, borrar 🗑️, cancelar ❌, copiar 📋,
  responder ↩️, reenviar ↪️, reenvío automático ⚙️, enviar 📨, remitentes 📞, palabras 💬.
  La bandera inglesa de «Acerca de» pasa a ser 🇬🇧, la misma que en Configuración.
- **Los dos botones de reenvío del detalle ya no se llaman igual.** Antes ponía «Reenviar» en uno y
  «Reenviar a…» en el otro: ahora son **«↪️ Reenviar»** (mandar este mensaje a alguien) y
  **«⚙️ Reenvío automático»** (a quién se le reenvían los SMS de este remitente), este último a lo
  ancho para que el texto quepa entero; «Responder» sube al lado de «Reenviar».
- **En Configuración, los números también se borran con su botón** de papelera (con confirmación) en
  vez de deslizando: deslizar competía con el toque que abre «Qué SMS recibe», igual que pasaba en el
  buzón. La ayuda de la pantalla lo dice ya así.

### 🐛 Corregido
- La versión del menú lateral estaba escrita a mano y se había quedado en la 2026.08.02.0; ahora se
  lee del propio paquete.

## [2026.09.23.0] - 2026-09-23

### ✨ Agregado
- **Borrar mensajes sin deslizar.** Cada mensaje de la lista lleva su propio botón de papelera:
  deslizar para borrar abría el detalle del SMS en vez de borrarlo (en Android el `SwipeView` de la
  fila se comía el gesto), así que se ha quitado el deslizamiento.
- **Selección múltiple en el buzón.** El botón ☑️ de la cabecera entra en modo selección: cada fila
  enseña su casilla, tocar la fila la marca o la desmarca, el pie ofrece marcar o desmarcar todo y
  **🗑️ Eliminar (n)** borra de una vez los marcados (con una confirmación que dice cuántos son). Si
  alguno no se puede borrar, se sigue con el resto y se avisa de cuántos se borraron. El botón de
  atrás sale del modo selección en vez de cerrar la aplicación.
- **Reenviar un mensaje desde su detalle.** Botón **↪️ Reenviar**: pregunta a quién (los números de
  destino ya configurados o cualquier otro) y abre la redacción con el texto ya puesto, precedido de
  «De: <remitente>», para retocarlo antes de enviarlo. Es distinto de «📤 Reenviar a…», que configura
  el reenvío automático de ese remitente.

## [2026.09.22.2] - 2026-09-22

### ✨ Agregado
- **«📤 Reenviar a…» en el mensaje**: abriendo un SMS recibido, un botón deja configurado en dos
  toques a quién se le reenvían los mensajes de ese remitente, sin pasar por Configuración. Pregunta
  a qué número (los ya configurados o uno nuevo) y qué mandarle: **todos los SMS de ese remitente** o
  **solo los que contengan una palabra o frase**. Si ese número recibía todos los SMS, avisa de que
  al poner la condición dejará de recibirlos todos; y si ya tenía palabras puestas, lo dice en la
  confirmación (los mensajes del remitente también tendrán que cumplirlas).

## [2026.09.22.1] - 2026-09-22

### ✨ Agregado
- **Cada número decide qué SMS recibe.** Por defecto le llegan **todos**, como hasta ahora. Tocando
  un número de la lista se abre «Qué SMS recibe», donde se puede apagar «Todos los SMS» y poner:
  - **Solo de estos remitentes**: uno o varios teléfonos (a mano o desde el selector de contactos).
    Vale con que el SMS venga de uno de ellos; el número se compara por sus últimos 9 dígitos, así
    que da igual si llega con prefijo de país o sin él.
  - **Que contenga estas palabras o frases**: una o varias. Vale con que aparezca una, y no
    distingue mayúsculas ni acentos («PAGO» encuentra «pagó»).
  - Con las dos cosas puestas hay que **cumplir las dos**: que venga de ese remitente **y** que
    contenga una de esas palabras.
  - La lista de números enseña debajo de cada uno qué recibe («Le llegan todos los SMS», «Solo de 2
    remitente(s) · con 3 palabra(s) o frase(s)»). Se guarda al momento, sin botón de guardar.

### 🔧 Cambiado
- Los destinos se guardan en `destinations` (número + filtros) y se sigue escribiendo `phones` (solo
  los números) para que una versión anterior instalada encima siga reenviando a todos.

## [2026.08.28.0] - 2026-08-28

### ✨ Agregado
- **Pantalla de detalle del mensaje** (`MessageDetailPage`): tocar un mensaje ya no salta directo
  a responder, sino que muestra el **texto completo**. En la lista solo cabe un extracto de 100
  caracteres, así que un SMS largo no había forma de leerlo (nota de autor del 2026-08-24)
- **Copiar el número** del remitente con un botón junto a la cabecera, y copiar el texto del
  mensaje (notas de autor del 2026-08-24)
- **Los enlaces web del mensaje se pueden pulsar** y abren el navegador. Se reconoce `http(s)://`
  y también el `www.` suelto, que es como los escriben la mitad de los SMS comerciales; un `Label`
  de MAUI no detecta URL por su cuenta, así que el cuerpo se compone en tramos (nota de autor del
  2026-08-24)
- **Responder** sigue estando, ahora como botón de la pantalla de detalle

## [2026.08.07.0] - 2026-08-07

### 📋 Cumplimiento de políticas
- **Política de privacidad propia** ([`PRIVACY.md`](PRIVACY.md)): detalla el tratamiento de datos
  con el enfoque de app de SMS predeterminada, permiso a permiso, y deja explícito que el reenvío
  viaja por la red del operador sin servidor intermedio. Es coherente con declarar "no se recopilan
  datos" en la sección Seguridad de los datos de Play

### 🔧 Cambiado
- Versión regenerada a fecha de hoy (`202608070`). El binario `202608020` quedó atrapado en el
  canal *internal* mientras Google revisaba `202606260` en Alpha y `202607280` en producción, que
  no incluyen `SmsDeliverReceiver` ni `MmsDeliverReceiver`: de ahí el rechazo del 2026-08-06 por
  *"does not appear to have default handler capability"*. Sin cambios funcionales respecto a
  `202608020`

## [2026.08.02.0] - 2026-08-02

### ✨ Agregado
- **Buzón de mensajes** (`MessagesPage`): lista de SMS recibidos y enviados leídos del proveedor
  del sistema, con marcar como leído, borrar deslizando y responder tocando el mensaje
- **Redacción de mensajes** (`ComposePage`): destinatario con selector de contactos, contador de
  caracteres y partes del SMS, y envío real guardado en Enviados
- **Petición del rol de app de SMS predeterminada** desde el propio buzón

### 🔧 Cambiado
- `ComposeSmsActivity` deja de ser un redirector vacío: extrae destinatario y texto de los intents
  `sms:`/`smsto:` (`sms_body`, `EXTRA_TEXT`, parámetro `body`) y abre la pantalla de redacción
- `HeadlessSmsSendService` deja de ser un no-op: envía de verdad la respuesta rápida a una llamada
  entrante y la guarda en Enviados
- "Mensajes" pasa a ser la primera entrada del menú

### 🐛 Correcciones
- **Detección de "app de SMS predeterminada" en Xiaomi/HyperOS**: se consulta `RoleManager`
  (fuente de verdad desde Android 10) en lugar de `Telephony.Sms.GetDefaultSmsPackage`. Estos
  dispositivos conceden el rol dejando `Settings.Secure.sms_default_application` a null, con lo
  que la app se creía no predeterminada: mostraba el aviso de forma permanente, bloqueaba el
  borrado de mensajes y no inhibía el camino `SMS_RECEIVED` (doble reenvío)
- La carpeta `_RECUPERADO_DEL_DLL` (volcado decompilado de referencia) se excluye de la
  compilación: duplicaba tipos y rompía el build

### 📋 Cumplimiento de políticas
- Los cuatro componentes obligatorios de app de SMS por defecto están implementados, no declarados
  en vacío. Es el requisito de la política de Permisos SMS/Call Log de Google Play, que prohíbe
  pedir permisos sensibles para funciones no implementadas (rechazo del 2026-08-02, routing ZLFS)
- **Ficha de Play reescrita**: `PlayStoreListing.es-ES.json` seguía con el texto centrado en el
  reenvío, que es el caso de uso prohibido. Ahora presenta la app como gestor de SMS
  predeterminado, tal y como exige la política de promocionar la función que justifica el permiso
- **Permisos de la ficha alineados con el manifest**: `ficha.md` declaraba `READ_CONTACTS` e
  `INTERNET`, que la app no pide. Declarar permisos que el APK no usa es motivo de rechazo

## [2026.06.26.0] - 2026-06-26

### ✨ Agregado
- **Soporte multiidioma**: Localización completa en Español e Inglés
- **Detección automática de idioma**: La aplicación detecta el idioma del dispositivo automáticamente
- **Fallback a inglés**: Si el dispositivo no está en español, se muestra en inglés por defecto
- **Servicio de localización**: ILocalizationService para gestionar strings localizados
- **Strings localizados**: Todos los textos de la interfaz traducidos

### 🐛 Correcciones
- Actualización de versión a 2026.06.26.0

## [1.10.0] - 2024-12-19

### ✨ Agregado
- **Selección desde contactos**: Nueva funcionalidad para seleccionar números desde la lista de contactos
- **Interfaz de búsqueda de contactos**: Búsqueda y filtrado en tiempo real
- **Sistema dual de comunicación**: Eventos + MessagingCenter para mayor robustez
- **Prevención de bucles infinitos**: Sistema completo de detección y prevención
- **Logs de depuración**: Sistema de logging detallado para troubleshooting
- **Validación mejorada**: Comparación inteligente de números de teléfono
- **Formato identificable**: Mensajes reenviados con prefijo `[SMSForwarder]`

### 🛡️ Seguridad
- **Detección de bucles**: Previene reenvíos infinitos entre dispositivos
- **Validación de remitente**: Verifica si el mensaje proviene de un número en la lista
- **Detección de duplicados**: Evita reenvíos múltiples del mismo mensaje

### 🎨 Interfaz
- **Botones con iconos**: "📝 Agregar Número" y "👥 Desde Contactos"
- **Diseño moderno**: Interfaz actualizada con Material Design
- **Feedback visual**: Confirmaciones y mensajes de error mejorados

### 🔧 Técnico
- **Arquitectura mejorada**: Servicios con inyección de dependencias
- **Manejo de permisos**: Gestión automática de permisos de contactos
- **Compatibilidad**: Soporte para Android 7.0+ (API 24)

## [1.7.0] - 2024-12-18

### ✨ Agregado
- **Reenvío automático de SMS**: Funcionalidad principal implementada
- **Gestión de números**: Agregar y eliminar números de destino
- **Validación de números**: Verificación de formato de números telefónicos
- **Interfaz de usuario**: Diseño inicial con navegación por pestañas
- **Página de diagnósticos**: Herramientas para verificar permisos y funcionalidad
- **Persistencia de datos**: Almacenamiento local de configuración

### 🔧 Técnico
- **Base .NET MAUI**: Migración completa a .NET MAUI
- **Arquitectura MVVM**: Implementación de patrón MVVM
- **Servicios asíncronos**: Operaciones no bloqueantes
- **Manejo de permisos**: Gestión de permisos de SMS

### 📱 Android
- **BroadcastReceiver**: Recepción de SMS en tiempo real
- **Permisos nativos**: Integración con sistema de permisos Android
- **Optimización de batería**: Configuración para funcionamiento en segundo plano

## [1.0.0] - 2024-12-15

### ✨ Agregado
- **Proyecto inicial**: Configuración base del proyecto
- **Estructura básica**: Organización de carpetas y archivos
- **Configuración MAUI**: Setup inicial de .NET MAUI
- **Iconos y recursos**: Recursos gráficos básicos

---

## Tipos de Cambios

- `✨ Agregado` para nuevas funcionalidades
- `🔧 Cambiado` para cambios en funcionalidades existentes
- `❌ Obsoleto` para funcionalidades que serán removidas
- `🗑️ Removido` para funcionalidades removidas
- `🐛 Corregido` para corrección de bugs
- `🛡️ Seguridad` para vulnerabilidades corregidas