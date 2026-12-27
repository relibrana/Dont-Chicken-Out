# Sistema de Ítems — Estado de implementación y guía de wiring

> Código: **10/10 ítems del catálogo implementados** (ago 2026). La bomba ya existía; la llanta (`Tire`, antes `SpringDisc`) es la evolución del disco (sustituye al disco colocable — confirmado por diseño); el resto es nuevo.
> Wiring: **hecho** — prefabs en `Assets/Prefabs/Items/` y `Assets/SOs/ItemsPool.asset` poblado con pesos (autoría directa de YAML).
> Falta: playtest de valores, sprites/VFX/SFX finales (todos los visuales son el sprite de la bomba tintado).
> Fuente de diseño: doc del GD "Sistema de Ítems — Investigación y Candidatos".

## Cambios de dic 2026 (rama de Mateo, GDD 0.7.0)

**Donde esto choque con lo de abajo, vale esto.** Detalle en `Docs/prototipo-cambios.md`.

- **Súper patada** (15 s): se **carga manteniendo** la patada y sale al soltar; se puede mover mientras carga y volver a cargar. Barra de 3,5 s: menos de media, patada normal; desde media (naranja), aturde 1,25 s y rompe la pieza; llena (roja), mata. Desde media barra corre un 33 % más lento.
- **Papa caliente**: velocidad ×1,2 y contador rojo de segundos junto a la papa. La explosión mata a todos en el radio salvo al metálico, y se puede devolver al instante.
- **Pollo metálico** (10 s): recibe el 15 % de cada patada, patea ×1,62 y quita 2 vidas a la pieza; caer sobre una pieza le quita 1. Empuja piezas como un pollo normal; a él se le empuja al 70 %. El POW no lo aturde y el yunque lo rebota hacia un lado.
- **Doble salto** (10 s): contorno brillante en vez de tinte; parpadea los últimos 2 s.
- **Moco**: sin tope de tiempo, 7 pulsaciones (moverse, saltar o patear); la patada de otro cuenta como una más; las del metálico valen 2. Barra sobre la cabeza. *Mateo tiene su diseño en revisión.*
- **Llanta**: rebota desde el centro hacia donde la tocas, siempre a 20 (hacia arriba, máximo 15). La patada la manda según desde dónde la golpeas.
- **Bomba**: círculo punteado con su alcance. Pateada vuela como una pelota y se pega a lo primero que toca.
- **POW**: la cámara sigue temblando suave durante los 2,5 s del aturdimiento.
- **Yunque**: aparece por encima del pollo más alto, así alcanza a quien esté fuera de cámara.
- **Huevo** (`ItemCapsule`): con una pieza encima se rompe en 1 s y el ítem se pierde. Si le cae en la cabeza a un pollo, se rompe y el ítem es suyo.

## Cambios de nov 2026 (alineado con el GDD de Obsidian)

- **Hueco de ítem y botón propio** (`Player/PlayerItemSlot`): los ítems manuales (bomba, llanta, moco, POW, teleporte) ya **no sustituyen la pieza en la mano**: van a un hueco aparte y se usan con `UseItem` (RB/RT en mando, Q en Teclado1, / en Teclado2). Un solo ítem: si ya llevas uno y rompes otra caja, el nuevo se pierde. Se pierde al morir. El **icono** flota sobre la cabeza (`HoldableItem.Icon`, por defecto su sprite). Los automáticos siguen aplicándose al romper la caja.
- **Asignación por tercios**: `ItemsPool.asset` tiene pesos por tercio de la cámara (tabla del GDD); el ítem se decide al romper la caja según el tercio de quien la rompe. El peso plano queda de respaldo.
- **Bomba**: se queda **fija** donde choca (pieza, caja o pared) y carga ahí; rebota en pollitos y llantas en vuelo; la patada la **desliza** (rebota) y sigue cargando; fuera de cámara sin chocar explota a los 3,5 s. La explosión rompe piezas enteras, cajas (ítem perdido), llantas y bombas cargando (sin explotar); el metálico sobrevive (`Items/Throwing/ExplosionBlast`).
- **Llanta**: collider ~2 bloques; rebote = **velocidad invertida** de quien llega; **se patea** (se desliza y se vuelve a fijar); solo la rompen explosión o yunque.
- **Moco**: frames de `Item_MocoSplash`: 0 ítem, 1 en vuelo, 2-3 se llena, 4-9 bucle. Rebota en paredes, la patada lo **desvía**. Contra una pieza la vuelve **mocosa** (`MocoPiece`, overlay por bloque): atrapa al primero que la toca o la patea y absorbe esa patada. Liberarse: **salto o patada**, 5 pulsaciones, sin descarga; la patada de otro te suelta.
- **Pollo metálico**: planea (cae ×2 más rápido), se le puede empujar (masa ×3), empuja piezas ×1,5, inmune a bomba/papa/yunque (el yunque lo rebota), parpadea el último segundo.
- **Yunque**: rompe cajas, llantas y bombas a su paso; deja de afectar por debajo de la cámara.
- **POW**: quien está sobre otro pollito se salva; el aturdido no planea.
- **Teleporte**: sprite/icono = recorte `Item_TeleportPoof_Icon` (frame 1 del poof). Se encoge, **desaparece 0,6 s** (`goneSeconds`: sin física, nada lo toca ni lo mata, etiqueta e icono ocultos) y reaparece en el destino calculado al llegar.

## Arquitectura (resumen para el equipo)

- **`ItemsPoolSO`** — pool con pesos por ítem (palanca "Distribución" del doc). La cápsula tira de aquí; sin asset asignado cae al azar uniforme viejo.
- **Dos tipos de premio de cápsula:**
  - `HoldableItem` — va a la mano y sustituye el bloque (lanzables, teleporte).
  - `IInstantItem` — se aplica al instante al romper la cápsula y **conservas tu bloque** (estados propios: súper patada, papa, yunque, metálico, doble salto).
  - **Excepciones (sep 2026), por petición de diseño (la activación automática confundía):** el **teleporte** pasó a `HoldableItem` (se lleva en la mano y lo activas con el botón de colocar) y el **POW** pasó a `ThrowableItem` (se lanza como el moco y la cuenta atrás arranca en el impacto).
- **`PlayerItemState`** — base de estados con temporizador en el jugador: tinte placeholder, limpieza automática al morir o acabar la ronda (`isOnGame`), y hooks a `PlayerMovement` (multiplicadores de velocidad/salto/gravedad, salto aéreo, congelación) y `PlayerController` (bloqueo de input, inmunidad a empujes).
- **`ThrowableItem`** — lanzables: se llevan en la mano y con el botón de colocar se **lanzan** (sin checks de suelo/overlap). Apuntado v1 = dirección del sprite + ángulo fijo serializado (no existe input de apuntar; Move es un eje 1D).

## Prefabs y pool (hechos — verificar al abrir Unity)

Todo vive en `Assets/Prefabs/Items/`. `Assets/SOs/ItemsPool.asset` ya tiene las 10 entradas; pesos sugeridos (letales pesan menos, palanca del doc):

| Prefab | Peso | Valores serializados (default / rango doc) |
|---|---|---|
| `BombItem` (existente) | 20 | **ahora lanzable** (sep 2026): vel 12, ángulo 25°, grav 2 · la mecha arranca al lanzarla (2 s) · respiración de 1.5 a 9 Hz + mecha procedural · sacudón 0.25 s / 0.55 u y explosión paneada · conserva `KickResponse`, se puede patear en el suelo |
| `Tire` (= **Llanta**, ítem 5; antes `SpringDisc`) | 12 | ahora lanzable: vel 12, ángulo 25°, grav 2 · conserva su rebote (25,35) y squash/recoil · empuje al impactar en vuelo (8,6) |
| `MocoProjectile` | 12 | lanzamiento: vel 12, ángulo 25°, grav 2 · 7 pulsaciones, sin descarga ni tope de tiempo, trampa un solo uso ✔ |
| `DoubleJumpPickup` | 12 | duración 10 s, altura 2º salto ×0.95, repetible ✔ |
| `TeleportPickup` | 10 | **en mano**, se activa con el botón de colocar · destino = jugador vivo más alto · altura 2.5, capas ocupadas = Ground+Block, +1 salto aéreo al llegar · animación (oct 2026): se encoge en 0,15 s, reaparece y crece en 0,2 s con un pequeño rebote (`TeleportState`, sin control mientras dura; el destino se calcula al reaparecer) |
| `PowPickup` | 8 | **holdable, no se lanza** (oct 2026): al pulsar colocar desaparece y arranca la cuenta, centrada en pantalla · cuenta desde 3, stun 2.5 s, sacudón 0.22 s / 0.9 u |
| `MetalChickenPickup` | 5 | duración 10 s, salto ×1 (**no se recorta**), gravedad general ×1, gravedad de caída ×1.8, patada ×1.62, planea |
| `HotPotatoPickup` | 4 | **ventana absoluta** 8 s (no se resetea al pasarla), vel ×1.2, radio 2.0, empuje 60 atenuado (= bomba), capas explosión = Player+Block · **se pasa pateando**, no por contacto |
| `SuperKickPickup` | 4 | duración 15 s, carga 3,5 s (`SuperKickState.ChargeSeconds`), empuje con la barra llena ×2. Desde media barra rompe la pieza de un golpe (fijo en código) |
| `AnvilPickup` | 3 | vel caída 14, aviso 1 s (columna `AnvilZone`: se abre 0,3 s + flechas 0,7 s), no se detiene al matar; referencia a `Anvil.prefab` (kinemático + trigger, layer Ground) |

Para probar un ítem aislado: su peso a 100 y el resto a 0. Opcional: añadir prefabs a `Pooled Items` del PoolingManager (amount 2–3) para pre-instanciar; si no, se instancian al vuelo.

**Checklist de verificación al abrir Unity** (los prefabs/asset se escribieron por YAML a mano):
1. Los prefabs de `Assets/Prefabs/Items/` abren sin warnings y su script está asignado (no "Missing Script").
2. `ItemsPool.asset` muestra las 10 entradas con prefab y peso (ninguna en None).
3. En los lanzables **y en los dos prefabs reconstruidos en sep 2026** (`TeleportPickup` como holdable y `PowPickup` como lanzable: raíz con Rigidbody2D + hijo `Sprite` con SpriteRenderer y CircleCollider2D), los campos `colliders`/`rb2d`/`spriteRenderers` apuntan a sus propios componentes.
4. Los sprites son el de la bomba tintado (moco verde, llanta oscura, yunque gris, teleporte morado, POW amarillo) — placeholder hasta tener arte.

POW crea su propio canvas en runtime (placeholder hasta integrarlo a UIManager). Ningún otro sistema requiere tocar escenas.

## Plan de pruebas (por ítem)

1. **Pool**: pesos 100/0 reparten como se espera; sin asset asignado la cápsula sigue funcionando como antes.
2. **Súper patada**: tinte naranja; patada mata al rival (no a ti); rompe sub-bloques de una; parpadea el último segundo; expira limpio; morir con el estado activo no deja el tinte pegado.
3. **POW**: se lleva en la mano y **no se lanza** (oct 2026, antes era lanzable): al pulsar colocar el POW desaparece y arranca la cuenta 3-2-1-JUMP! centrada en pantalla; al llegar a cero aturde a todos los que estén en el suelo, el que lo usó incluido. Funciona como el teleporte: hereda de `HoldableItem`.
4. **Moco**: impacto a jugador lo congela en el sitio (ni gravedad); se sale llenando la barra de forcejeo — **patada 2 puntos, izquierda/derecha 1 punto**, y la barra se descarga sola a 3 puntos/s, así que hay que machacar rápido (el tinte se aclara según se llena); cada pulsación **tira del pollo hacia el lado que pulsaste** (0.08 u con movimiento, 0.18 u con patada) y el moco lo devuelve al centro; a los 3 s se libera solo (accesibilidad); impacto en pared/bloque deja mancha verde que atrapa al que la toca; tras liberarse hay ~1 s de inmunidad a re-pegarse.
5. **Llanta**: vuela con arco; pega en pared/bloque y queda fija toda la ronda; rebota a CUALQUIER jugador (portador incluido); si golpea a un jugador en vuelo lo empuja y queda suspendida ahí.
6. **Papa caliente**: portador más rápido y con la papa encima de la cabeza (`HotPotatoVisual`, oct 2026), que bombea cada vez más rápido como la bomba y explota con la explosión de la bomba en su posición. **El temporizador es una ventana absoluta**: arranca cuando aparece la papa y no se reinicia con los traspasos — pasa de mano en mano con el tiempo que queda y el parpadeo sigue acelerando desde donde iba. **Patear a otro** la transfiere (se puede devolver al instante; antes, 0.5 s de gracia); chocar con él NO hace nada; al llegar a cero muere quien la tenga en ese instante, da igual hace cuánto se la pasaron, y también los pollitos dentro del radio, salvo el metálico; las piezas que toca se rompen enteras; morir por otra causa NO explota.
7. **Teleporte**: se queda en la mano hasta que lo activas con el botón de colocar (desde el suelo o en el aire); apareces ~2.5 sobre el **rival vivo que va más alto**; si arriba hay bloques, busca hueco más arriba; al llegar recibes **1 salto aéreo de un solo uso** para poder reaccionar; sin rivales vivos se consume sin efecto.
8. **Yunque**: se abre una columna de aviso en tu X (`Zona-Yunque` se ensancha de 0 a 1 y encima entran las flechas con un fundido, ~1 s, oct 2026) y al terminar cae; cae recto matando jugadores (tú incluido si te quedas debajo) y borrando los sub-bloques que atraviesa; sigue hasta abajo y despawnea.
9. **Metálico**: **el salto es el mismo que el de un pollo normal** (referencia: Mario metálico) pero la caída es mucho más pesada y no planea; patadas/bombas/muelles no lo empujan (la bomba SÍ lo mata); su patada empuja bastante más fuerte; expira limpio.
10. **Doble salto**: un salto extra en el aire (recargable al aterrizar por default); sirve para recuperarse tras una patada; interactúa con el planeo (mantener salto tras el 2º salto planea — validar sensación, doc §A.4).
11. **Bomba**: se lanza en arco con el botón de colocar, sin checks de suelo ni de solape; la mecha arranca en el aire y estalla donde esté a los 2 s; al caer recupera su gravedad normal y un rival puede patearla lejos antes de que reviente.
12. **Combos**: súper patada + metálico multiplican empuje; aturdido puede recibir la papa; morir en cualquier estado limpia tintes y multiplicadores.

## Decisiones v1 — validar con los design leads

1. **Resuelto (nov 2026):** hay hueco de ítem y botón propio (ver arriba). Los automáticos (súper patada, papa, metálico, doble salto, yunque) siguen activándose al romper la caja; teleporte y POW se guardan y se usan con el botón.
2. **Apuntado v1 = dirección + ángulo fijo**: no existe input de apuntar (Move es 1D). ¿Se añade apuntado real (stick/8-way) al esquema de controles?
3. **Resuelto (sep 2026): la bomba es lanzable**, como pedía el doc original y confirmó diseño. Se lanza igual que el moco y la mecha arranca en el lanzamiento, no al impactar (toggle `fuseStartsOnThrow` para probar la otra variante). No se queda clavada al chocar: sigue siendo un cuerpo físico pateable, que era su counterplay.
4. Los ítems instantáneos **no sustituyen el bloque en mano** (antes la cápsula siempre lo sustituía).
5. **Resuelto (dic 2026):** la explosión final de la papa caliente es **letal** para todos los pollitos dentro del radio, salvo el metálico, y rompe enteras las piezas que toca.
6. Moco como trampa: **un solo uso** por default para evitar stunlock junto a la mancha (el doc dice "permanece toda la ronda" — hay un bool serializado para probar ambas).
7. Metálico: "empuja bloques más rápido" no está implementado — el empuje de bloques es caminar contra ellos y escala con velocidad lateral; darle más velocidad contradice "más pesado". Definir qué significa exactamente.
8. Teleporte con hueco ocupado: resuelto como "sube hasta encontrar hueco libre" (el caso abierto del doc).
9. **Resuelto (ago 2026): la llanta sustituye al disco colocable.** `SpringDisc` (hoy `Tire`) ES la llanta (lanzable, fija toda la ronda) y `TireProjectile` se eliminó. Efecto secundario a vigilar en playtest: el disco viejo se podía patear para negar el atajo; la llanta fija es inamovible (según doc), así que ese counterplay desaparece.

## Utilidades compartidas nacidas aquí

- **`ScreenShake.Punch(duración, amplitud)`** (`Assets/Scripts/Camera/ScreenShake.cs`) — puerta estática al shake del rig, sin referencias ni null-checks en cada llamante. Lo usan la bomba y el POW. Si no hay rig en escena no hace nada, así que no rompe escenas de prueba.
- **`AudioManager.PlaySoundAt(id, posición)`** — SFX paneado por dónde ocurre en pantalla. Nació para la explosión de la bomba pero sirve para cualquier one-shot posicional.
- **`PlayerController.Rumble(low, high, duración)`** — vibración de mando; no hace nada en teclado, así que nadie tiene que comprobar el esquema antes de llamarla. Los motores siempre se apagan por temporizador.
- **`PlayerMovement.StopHorizontal()`** — corta el momento lateral sin tocar la caída. La usa el stun.
- **`PlayerController.VisualRoot`** — el rig visual del pollo. Lo que necesite sacudir o desplazar al pollo mueve esto y no el cuerpo (el cuerpo lo manda el Rigidbody2D).

## Pendientes técnicos

- **SFX**: los ítems nuevos no tienen claves de audio propias (solo reusan `tire_bounce` en la llanta). Definir eventos con el encargado de FMOD.
- **VFX/animaciones**: todo es tinte placeholder + parpadeos. Feather VFX / sprites reales pendientes.
- **UI real**: countdown POW y timer de papa deberían vivir en UIManager/HUD (hoy: canvas runtime y pulso de color).
- **Pooling de proyectiles**: moco/llanta persisten toda la ronda; si se abusa, integrarlos al PoolingManager (la ronda los limpia vía `ResetPool` solo si entran al pool de ítems). El yunque y la bomba ya pasan por el pool (oct 2026).
- **Netcode (Fusion 2)**: todos los temporizadores de gameplay de los ítems ya cuentan en el tick (oct 2026): estados del pollo, mecha de la bomba, cuenta del POW y aviso del yunque. Ver la tabla de arreglados de `Docs/deuda-tecnica.md`.
