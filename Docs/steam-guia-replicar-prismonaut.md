# Subir un juego a Steam desde cero — guía para repetirlo en Prismonaut

Basada en lo que hicimos con DCO entre el 23 nov y el 4 dic 2026 (ver `Docs/steam-upload.md` para el caso DCO). Fuente original: video "How to Upload a Game to Steam - Step by Step Guide" (AuroDev).

Todo lo de aquí deja el juego **privado**: solo lo ven las cuentas con acceso. Nada se publica hasta que alguien pulsa *Release* con la ficha y el build aprobados por Valve.

---

## 0. Conceptos (lo mínimo para no perderse)

| Término | Qué es | Analogía |
|---|---|---|
| **Partner** | La organización que firma con Valve y cobra. Las apps viven dentro. | La empresa |
| **App** | Un juego (o demo, playtest, DLC). Tiene su **App ID**. | El proyecto |
| **Depot** | Un paquete de archivos que se entrega a un grupo de jugadores (todo el juego de Windows = un depot). Tiene su **Depot ID**. | Una caja con etiqueta |
| **Build** | Una subida. Inmutable, con **BuildID**. | Un commit |
| **Branch** | Puntero a un build. `default` = lo que recibe todo el que tiene el juego. | Una rama |
| **Package** | Da *licencia* para descargar depots (el de la tienda, el de desarrolladores, keys). | El permiso de entrada |

- **Update** = subir build nuevo y mover `default` a él. Los jugadores solo bajan los trozos que cambiaron.
- **Rollback** = mover `default` al build anterior. Un clic, sin recompilar.
- **Demo / Playtest / DLC** son apps aparte con su propio App ID; el proceso de subida es el mismo.
- En la web de Steamworks en español: Depots = **Repositorios**, Builds = **Compilaciones**.

---

## 1. Cuentas y permisos (lo que más nos costó)

Un usuario de Steam puede estar en **varios partners**. Se cambia con **Cambiar de organización** (o el desplegable bajo tu nombre, arriba a la derecha).

- **DCO** vive en el partner **BN TECH CONSULTING** (id. 405082).
- **Prismonaut** vive en el partner de **Gianfranco** (id. 380395).

**Antes de copiar cualquier número, comprueba en qué organización estás.** Si subes con el App ID equivocado, el build acaba en el juego de otro equipo.

Los permisos van en **dos niveles**, y hacen falta los dos:

1. **Partner:** estar dentro de la organización (te invitan, aceptas, un admin aprueba).
2. **App:** permisos sobre ese juego concreto. Estar en el partner **no da acceso a ninguna app** por sí solo; con DCO nos pasó exactamente eso.

Permisos de app necesarios para la parte de builds (ninguno toca dinero):

- **Edit App Metadata** — subir builds, launch options, branches.
- **Publish App Changes To Steam** — mover `default`, publicar la configuración.
- **View Error Data** (opcional) — crash reports.

Lo demás (finanzas, impuestos, precios, keys, usuarios, firma) no hace falta.

**Lecciones de la invitación a BN TECH:**
- El email de la invitación **solo lleva el enlace**. La cuenta que entra al partner es la de Steam con la que inicias sesión al aceptarla.
- Si falla con "Invite Failed", probar con **otro email**. El primero ya estaba registrado como usuario de Steamworks en otro partner.
- Tras varios intentos fallidos, Steam **bloquea dar permisos hasta el día siguiente**. No insistir.
- Al aceptar, un **admin tiene que aprobarte** en Usuarios y permisos > Administrar usuarios.

**Para Prismonaut:** ya estás en el partner de Gianfranco. Comprueba que tienes los permisos de app sobre Prismonaut abriendo su página en Steamworks. Si ves la pestaña SteamPipe con Compilaciones y puedes editar, está bien.

---

## 2. Datos de la app (5 min)

Steamworks → organización de Gianfranco → **Ver todas las aplicaciones** → **Prismonaut** → **Administrador de Steamworks**.

1. **App ID**: el número junto al nombre, arriba a la derecha, y también en la URL.
2. **SteamPipe > Repositorios**: el **Depot ID**. Normalmente es el App ID + 1, con nombre "Prismonaut Content".
   - Si hay **uno** con configuración "Todos": perfecto, no toques nada y **no pulses Guardar**.
   - Si no hay ninguno: hay que crearlo, añadirlo al **package de desarrolladores** (y al de la tienda) y guardar. Pregunta antes al equipo.

Apunta los dos números en el repo de Prismonaut.

| Dato | DCO (referencia) | Prismonaut |
|---|---|---|
| Partner | BN TECH CONSULTING (405082) | Gianfranco (380395) |
| App ID | 5513740 | `________` |
| Depot ID | 5513741 | `________` |

---

## 3. El build del juego

**Regla de oro: el ejecutable debe llamarse siempre igual**, sin espacios ni símbolos (por ejemplo `Prismonaut.exe`). La launch option de Steam apunta a ese nombre exacto; si cambia, el juego deja de arrancar desde Steam (es el error del video).

### Si Prismonaut es de Unity: reusar `SteamBuildTool`

Copia `DontChickenOut/Assets/Scripts/Editor/SteamBuildTool.cs` a `Assets/Scripts/Editor/` de Prismonaut y cambia **solo** esto:

| Qué | En DCO | Para Prismonaut |
|---|---|---|
| `ExeName` | `"DontChickenOut.exe"` | `"Prismonaut.exe"` |
| `DepotPrefKey` | `"DCO.Steam.DepotFolder"` | `"Prismonaut.Steam.DepotFolder"` (para que no comparta carpeta con DCO) |
| Ruta de los `[MenuItem]` | `"Tools/Don't Chicken Out/Steam/..."` | `"Tools/Prismonaut/Steam/..."` |
| Mensajes / comentario de cabecera | mencionan DCO | ajustarlos |

Qué hace el tool:
1. Construye las escenas activas de Build Settings para Windows 64 en `Builds/Steam/Windows/`.
2. Borra las carpetas `*_BurstDebugInformation_DoNotShip` / `DontShipItWithYourGame`.
3. Si elegiste carpeta de depot (dentro de `ContentBuilder`), la vacía y copia el build ahí.

Comprueba que `/[Bb]uilds/` está en el `.gitignore` de Prismonaut, para no commitear builds.

Sin Unity abierto también se puede compilar por línea de comandos:
```
Unity.exe -batchmode -quit -projectPath "<ruta Prismonaut>" -executeMethod SteamBuildTool.BuildFromCommandLine -buildTarget Win64
```

### Si no es Unity
Haz el build a mano y copia su contenido a la carpeta del depot (paso 4). Comprueba que el `.exe` queda en la **raíz** de esa carpeta.

**Antes de subir: abre el exe una vez.** Así, si luego falla en Steam, sabes que el problema es la configuración de Steam y no el juego.

---

## 4. SDK y carpeta del depot (5 min)

El SDK ya está en `E:\GameDev\SteamworksSDK\`. **Un mismo SDK sirve para todos los juegos**: no hay que descargarlo otra vez.

1. Crea una carpeta **solo para Prismonaut** dentro de content:
   ```
   E:\GameDev\SteamworksSDK\sdk\tools\ContentBuilder\content\prismonaut_windows\
   ```
   No reuses `content\windows`, que es de DCO; si no, subirías un juego dentro del otro.
2. En Unity (Prismonaut): **Tools > Prismonaut > Steam > Elegir carpeta del depot** → esa carpeta.
3. **Build Windows para Steam** → comprueba que `prismonaut_windows\Prismonaut.exe` existe.

Los VDF que genera el GUI llevan el ID en el nombre (`app_<AppID>.vdf`, `depot_<DepotID>.vdf`), así que los de DCO y Prismonaut conviven en `ContentBuilder\scripts\` sin pisarse.

---

## 5. Launch option (5 min, una sola vez)

En la app de Prismonaut: **Instalación > General** → **Añadir nueva opción de lanzamiento**:
- Ejecutable: `Prismonaut.exe` (exacto, en la raíz del depot)
- Sistema operativo: **Windows**
- Guardar.

Después: pestaña **Publicar** → *Prepare for Publishing* → *Publish to Steam* (pide escribir una palabra de confirmación). Esto **publica la configuración, no el juego**. Sin este paso la launch option no existe para el cliente.

---

## 6. Subir con SteamPipeGUI (15 min)

Abre `sdk\tools\SteamPipeGUI` (ya descomprimido). Guarda la configuración del **último juego** que usaste, así que **revisa cada campo**: probablemente tenga los datos de DCO.

| Campo | Qué poner |
|---|---|
| **App ID** | el de Prismonaut |
| **Build Description** | `v<versión> <qué cambia>` (ej. `v0.1.0 first upload`) |
| **Depot Configuration** (botón **Add Depot**) | Depot ID de Prismonaut → carpeta `content\prismonaut_windows`. **Quita la fila del depot de DCO** si aparece |
| **Set Live on non-Default Branch** | vacío (o `beta` cuando exista esa branch) |
| **ContentBuilder Path** | `E:\GameDev\SteamworksSDK\sdk\tools\ContentBuilder` |
| **Steam Login / Password** | tu cuenta (`asgrp`). Mejor desmarcar *Save Password* |

Orden de los botones:
1. **Generate VDFs**: la primera vez de cada juego, o al cambiar depots.
2. Marca **Preview Build** → **Upload**: es un ensayo; lista los archivos y no sube nada. Revisa que no haya errores.
3. Desmarca **Preview Build** → **Upload**: pide el código de **Steam Guard** y sube. Espera a `Success`.

Comprobar en el log (`ContentBuilder\output\app_build_<AppID>.log`):
```
Successfully finished AppID <AppID> build (BuildID <número>).
```
Apunta ese **BuildID**.

---

## 7. Poner el build en una branch (3 min)

**SteamPipe > Compilaciones** → busca tu BuildID → en su desplegable elige **default** → **Vista previa del cambio** → página de resumen → **Publicar compilación ahora**.

La página de resumen muestra:
- *Id. de compilación actual*: lo que había (0 la primera vez).
- *Tamaño en disco* vs *Tamaño de la descarga*: la descarga va comprimida y en los updates solo cuenta lo que cambió.

**Aviso del teléfono/autenticador:** si la cuenta no tiene autenticador móvil, Steam avisa. **No bloquea mientras el juego no esté lanzado**, pero una vez lanzado no podrás cambiar `default` sin él, y al añadirlo te bloquea 3 días. Ponlo con tiempo (ver paso 10).

---

## 8. Que aparezca en tu biblioteca y probarlo

Para que un juego salga en tu biblioteca de Steam hacen falta:
1. **Licencia**: tu cuenta tiene el *package de desarrolladores*. Llega de una de estas formas:
   - **Autogrant**: un admin añade el package de dev como autogrant en tu grupo (o en "Everyone"). Es la forma limpia.
   - **Key de desarrollador**: Administrar claves → la activas en el cliente (*Juegos > Activar un producto en Steam*). Valve tarda unas horas en aprobar la petición.
   - Usar la **cuenta del estudio** que ya la tiene.
2. **Build en `default` + launch option publicada** (pasos 5 a 7).

Luego cierra Steam **del todo** (también la bandeja), ábrelo → biblioteca → **Instalar** → **Jugar**.

---

## 9. Cada update a partir de ahora (5 min + subida)

1. Sube la versión en Unity (Project Settings > Player > Version).
2. **Tools > Prismonaut > Steam > Build Windows para Steam**.
3. SteamPipeGUI: comprueba el App ID, cambia la descripción → **Upload** (sin Generate VDFs).
4. Compilaciones → build nuevo a la branch que toque.

Con la branch `beta`: sube siempre primero a `beta`, pruébalo desde Steam, y solo entonces mueve `default`.

---

## 10. Pendientes de seguridad y flujo (hacer una vez por cuenta/juego)

- [ ] **Autenticador de Steam Mobile** en la cuenta que sube builds. Hazlo cuanto antes por el bloqueo de 3 días.
- [ ] **Branch `beta` con contraseña** (SteamPipe > Compilaciones > crear rama). Los jugadores la eligen en Propiedades > Betas.
- [ ] Guardar App ID, Depot ID y primer BuildID en un doc del repo de Prismonaut (como `Docs/steam-upload.md` en DCO).

---

## Si algo falla

| Síntoma | Causa típica |
|---|---|
| No ves el juego en *Todas las aplicaciones* | Estás en otra organización (pulsa *Cambiar de organización*) o te faltan permisos de app. Prueba a abrir `partner.steamgames.com/apps/landing/<AppID>` directamente; la lista a veces se queda con la organización anterior |
| "Invite Failed" al invitar | Email ya usado en Steamworks → usar otro; tras varios intentos, esperar al día siguiente |
| Entraste al partner pero no ves la app | Falta el permiso **de app** (no basta con el de partner) |
| El juego no sale en la biblioteca | No tienes licencia (autogrant/key) o Steam no se reinició |
| Sale pero no instala | No hay build en `default` |
| Instala pero no arranca | Launch option mal escrita (nombre del exe exacto) o sin publicar; reinicia Steam |
| Upload falla con "access denied" | La cuenta no tiene *Edit App Metadata* / *Publish* sobre esa app |
| Subiste al juego equivocado | App ID o Depot ID de otro juego en el GUI. Revisa siempre la tabla del paso 2; el build mal subido no afecta a nadie mientras no lo pongas en una branch |
| El depot sube vacío o con el otro juego | La carpeta del depot del GUI no es `content\prismonaut_windows`, o el build falló |
