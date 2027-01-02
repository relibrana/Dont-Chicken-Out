# Prototipo de diseño — registro de cambios para programación

> **Rama `2026-12-18`: integrada el 24 dic 2026** (sin la zona de pruebas). Qué entró, qué se resolvió distinto y qué falta confirmar: `Docs/integracion-mateo.md`. Los comentarios `// Prototipo` de esa tanda ya no están en el código.
>
> **Rama `design-2026-12-30`: por revisar.** Es la primera sección de abajo.

Rama de prototipo de diseño de Mateo. No va a `main` tal cual: es un prototipo jugable para que programación vea **cómo tiene que sentirse** cada cosa y escriba el código de verdad.

**Cómo leer esto**

- **Se priorizó la velocidad sobre la calidad del código.** Los arreglos son rápidos, a veces parches. Pueden fallar en casos no probados o romper algo más adelante. Úsalos como **diagnóstico** del problema y como una solución posible, no como la solución final.
- Cada cambio está marcado en el código con un comentario `// Prototipo: ...`. Los del área de pruebas dicen `// Prototipo (sandbox): ...`. Buscar `Prototipo` en `Assets/Scripts` da el mapa completo.
- Lo marcado **[SANDBOX]** es solo para probar rápido. **No copiarlo al juego.**
- Nada de esto se probó con tests. Se probó jugando, en el sandbox de `Main_Level`.
- Lo que cambia el diseño respecto al GDD también está en la sección "Deuda de documentación" del doc de feedback de Mateo.

---

## Rama `design-2026-12-30` (desde `main` 84875d2)

Van dos tandas: `0ed80c3` (30 dic) y el reparto por fila con la partida contra CPU (2 ene, en el commit de este registro). Son arreglos de prototipo: valen como diagnóstico y como una solución posible, no como la final.

### Arte: placeholders hechos con IA

**No los hizo el equipo de Arte y no son la versión final, pero hay que guardarlos en `main` como placeholders** hasta que Arte haga los suyos:

- `Sprites/NewArt/Anim_Punch.anim`: el puñete de la súper patada. Se trajo para probar la **anticipación** (brazo atrás, puño que vibra), no como animación definitiva. El estado `Punch` está en `Con_Player.controller`.
- `Sprites/NewArt/Fuego/`: fuego amarillo, rojo y morado, humo y guante de boxeo.
- `Sprites/NewArt/Ovni/`: el ovni de la papa caliente, sus luces y el rayo.
- `Sprites/NewArt/Moco/`: manchas, capa de los bloques, moco sobre el pollito y gota. `Moco_item` y `Moco_vuelo` son copias en verde de `Item_MocoSplash`, que sí es de Arte y no se tocó.

Cada dibujo tiene su SVG al lado del PNG. El juego usa el PNG.

### Movimiento

- **Coyote time más corto.** 0,25 → 0,15 s, y solo flota a la altura del borde los primeros 0,05 s; después cae, pero todavía puede saltar. `coyoteTime` en `SOs/MateoSet1.asset`; `PlayerMovement.EdgeHang`.
- **Corrección de esquinas más generosa.** Hasta 0,28 (antes 0,15). `cornerCorrection` en `MateoSet1.asset`.
  - *Bug:* si venía andando hacia el bloque, el impulso lo metía otra vez debajo en el mismo tick. **Arreglo:** se corta la velocidad lateral en ese caso.
- **Corrección de borde con los pies.** Cayendo hacia una plataforma, si le faltan hasta 0,2 para llegar, sube. `ledgeCorrection`; `PlayerMovement.ApplyLedgeCorrection`.
- **Búfer para colocar (0,10 s) y para patear (0,05 s).** `placeBufferTime` y `kickBufferTime`; `PlayerController.FireBufferedActions`.
- **Impulso al saltar de una pieza empujada.** Se lleva la velocidad de la pieza (`_groundCarryX`). Antes se perdía al despegar.
- **Cabezazo.** Subiendo, darle a una pieza con la cabeza le quita 1 vida y corta la subida. Si toca dos piezas, daña las dos. No cuenta cayendo, rozando de lado ni al esquivar la esquina. `PlayerMovement.HeadbuttPieces`; `HeadCollider` queda solo para los huevos.
  - *Diagnóstico:* `HeadCollider` dañaba la pieza con solo rozarla.
- **Estado:** los valores nuevos están en `MateoSet1.asset`, que es el que usa `PlayerPrefab`.

### Pollo metálico → pollo gordo

El código conserva el nombre `Metal`.

- **Le crece la panza** en vez de volverse de metal (`ChickenSkin`). Es el mismo dibujo del cuerpo estirado, con un resorte; no es arte final. Mismas habilidades.
- **Quien lo patea sale rebotado**, a 0,64 de una patada normal (`KickCollider.BellyBounce`). No rebotan otro gordo ni una súper patada cargada.
- **Si llega aleteando no daña la pieza** (`PlayerMovement`, daño al aterrizar).

### Bomba

- **El alcance es un relleno rojo que late** con la respiración de la bomba, en vez del círculo punteado. Se dibuja por delante de piezas, pollitos e ítems (orden 390 en `Characters`). Perillas en `BombItem`: `RadiusEdgeAlpha`, `RadiusCentreAlpha`, `RadiusFalloff`.

### Súper patada (en prueba)

La versión principal cambia por completo (`SuperKickState`, `SuperKickPickup`, `PlayerAnimController`):

| Etapa | Cuándo | Qué hace al soltar | Velocidad |
|---|---|---|---|
| Amarillo | Al empezar | Patada normal | 0,7 |
| Rojo | A los 2 s | Aturde 1,25 s y rompe la pieza de un golpe | 0,6 |
| Morado | A los 5 s | Mata | 0,5 |

- **Sin barra ni tinte.** Un guante de boxeo dice quién tiene el ítem, cargue o no. El fuego sale al cargar, por delante del guante, y crece con él.
- **Anticipación:** el brazo se echa atrás y el puño vibra y crece (`WindUp`, `EnlargeFist`). Se mueven los huesos en `LateUpdate`, encima de lo que diga el Animator.
- **Aviso del final:** los últimos 3 s el guante y el fuego parpadean; al terminar, humo.
- **Alternativas guardadas, para comparar.** `SuperKickAlt1Pickup` (la barra de antes, con el puñete) y `SuperKickAlt2Pickup` (un toque lanza sola la carga de 1,25 s y siempre mata). Están en `ItemsPool` con **peso 0**, así que no salen en partidas. **No integrarlas** salvo que se pidan.
- **Riesgo:** el guante se alineó con las medidas de la pose quieta. Falta mirar cómo queda al correr, saltar y golpear.

### Papa caliente → ovni (en prueba)

El código conserva el nombre `HotPotato`.

- **Un ovni persigue al portador** y avisa con una, dos y tres luces, sin número (`HotPotatoVisual`). Se pasa con una patada, como antes. Mecha de 8 s, igual.
- **Elimina solo al portador.** Ya no hay explosión en área, así que no mata a otros ni rompe piezas, cajas o llantas.
- **Al pollo gordo solo le quita la panza.** Si el portador muere antes por otra causa, el ovni se va; antes la papa explotaba ahí.
- **La cámara y el marcador esperan** a que el ovni se vaya si se lleva al último rival (`GameManager.CheckWinner`). En esa espera el ganador no puede morir.
- **Sonido prestado:** usa el del teleporte (`GameplayAudio`) hasta que Audio haga el suyo.

### Moco

- **Ya no rebota.** En una pared o en el suelo deja una mancha de 1 bloque × 0,3 (`MocoPatch`, nuevo) que atrapa al primer pollito que la toque y desaparece. No tiene collider, para no estorbar al colocar piezas. Si choca con un huevo, una bomba o una llanta, se pierde.
- **Cubre cada bloque entero de la pieza** (`MocoPiece`).
- **El pollito atrapado queda cubierto por una masa** que pierde un pedazo por pulsación (`MocoStuckState`). Son 7 pulsaciones, igual que antes. El dibujo mide lo mismo que la zona que afecta, para que no engañe.
- **Sin barra de vida:** ya lo dice el moco que queda.

### Reparto por tercio de la cámara (en prueba, 2 ene)

Solo cambian pesos; el sistema de tercios es el mismo. Cada columna suma 100.

**Piezas, tercio superior** (`SOs/Blocks Pool/HardBlocks.asset`): Punto 45 → 50 y L/J 25 → 20. La O sigue en 20, la T en 10 y la I no sale. Los otros dos tercios no cambian.

**Ítems** (`SOs/ItemsPool.asset`), antes → ahora:

| Ítem | Abajo | Medio | Arriba |
|---|---|---|---|
| Doble salto | 20 | 15 → 0 | 0 |
| Llanta | 15 → 10 | 10 → 15 | 5 → 10 |
| Teleporte | 10 → 15 | 5 → 0 | 5 → 0 |
| POW | 10 | 10 | 5 → 15 |
| Moco | 5 | 5 → 20 | 20 → 25 |
| Pollo gordo | 0 → 5 | 5 → 15 | 20 → 10 |
| Bomba | 10 | 15 | 10 → 5 |
| Súper patada | 5 | 15 | 5 → 0 |
| Ovni | 10 → 5 | 15 → 5 | 15 → 25 |
| Yunque | 15 | 5 | 15 → 10 |

- **Intención:** abajo, ítems para remontar; al medio, para pelear; arriba, para complicarle la ventaja al primero.
- **Por confirmar jugando:** si el que va primero llega de verdad al tercio superior. Leyendo el código de la cámara, parece quedarse casi siempre en el del medio.

### CPU

- Se adaptó a la súper patada por etapas, dejó de huir de la papa caliente ajena y esquiva las manchas de moco (`CpuBrain`, `CpuBrain.Fight`, `CpuItems`). **No se probó en partida.**

### Sin probar

- Partidas completas de 2 a 4 jugadores entrando por el Lobby. Mateo lo jugó en el área de pruebas, con un muñeco quieto.
- Ningún cambio se probó pensando en netcode.

### [SANDBOX] Área de pruebas — no copiar al juego

Se activa con **Play directo en `Main_Level`**, solo en el editor. Entrando desde el Lobby no hace nada. Casi todo vive en `Manager/Sandbox.cs`; el resto depende de `PlayersManager.IsSandbox` e `IsDummySandbox`.

| Qué hace | Dónde |
|---|---|
| Por defecto: P1 contra 3 CPU de nivel 5, con cámara, listón y huevos normales, sin sumar rondas | `PlayersManager.SeatSandbox` |
| Tools > Don't Chicken Out > Zona de pruebas contra 3 CPU: desmarcada, vuelve el muñeco. Lo de abajo solo vale con el muñeco | `Sandbox.WantsCpuMatch`, `PlayersManager.IsDummySandbox` |
| Sin las rayas del plan de cada CPU (Gizmos), en las dos | `CpuBrain.OnDrawGizmos` |
| P1 con teclado y mando a la vez, y un muñeco quieto al centro | `PlayersManager` (`Start`, `SeatSandbox`, `SeatCpu` con nivel 0) |
| Un huevo siempre disponible; con 1–5 se elige el ítem (ovni, súper patada, alternativas 1 y 2, moco) | `Sandbox`, `ItemsPoolSO.GetWeightedPrefab`, `HorizontalSpawner` |
| 6: el huevo cae sobre P1 y el ítem se sortea según su tercio | `Sandbox` |
| G: el muñeco se vuelve gordo o normal | `Sandbox` |
| Dos piezas colgadas y la tecla H, para probar el cabezazo (provisional) | `Sandbox` |
| Nadie suma rondas ni sale el marcador, la cámara no sube y no hay listón | `GameManager`, `CinemachineVerticalRig2D`, `ProgressionManager` |

---

## Rama `2026-12-18` (desde `main` a11a968)

Commits: `14abffb` (movimiento, patada, piezas y sandbox) y el commit de este registro (ítems y arreglos).

### Movimiento y cuerpo del pollito

- **Movimiento más rápido de responder.** Arranque y frenado separados, más control en el aire y salto de 3,5 bloques. Valores en `SOs/MateoSet1.asset` y `SOs/BasePlatformerValues.asset`:
  - `maxSpeed` 8,5 → 9,5
  - `accelerationTime` 0,25 → 0,1
  - `decelerationTime` 0,1 → 0,035
  - `airAccelerationTime` nuevo (0,08)
  - `peakHeight` 3 → 3,5
  - `glideFallSpeed` nuevo (2,8)
  - Código en `Player/PlayerMovement.cs`.
- **Cuerpo con pies y cabeza planos.** `PlayerMovement.Awake` cambia la cápsula por un `BoxCollider2D` con `edgeRadius` 0,12, así las esquinas quedan redondeadas. Antes la base redonda resbalaba del borde de los bloques y otro pollito no podía pararse en la cabeza. La corrección de esquinas usa ahora `OverlapBox`/`BoxCast`.
  - *Bug que trajo:* el pollito flotaba, porque los rayos de suelo chocaban con su propio cuerpo. **Arreglo:** `RaycastNonTrigger` ignora el propio Rigidbody y lo que el rayo ya empieza tocando.
  - *Bug que trajo:* el pollito se quedaba colgado en las esquinas y después caía de golpe con la velocidad acumulada. **Arreglos:**
    - Los rayos de los pies cubren todo el ancho del cuerpo.
    - Si la física frena la caída, la velocidad del código se iguala a la del Rigidbody.
    - `_freshImpulse` evita que ese ajuste borre los empujones hacia abajo, como el de la llanta.
  - **Estado:** funciona en lo probado. Es un parche; vigilar cuerpos raros y pendientes.
- **Animación de suelo más estable.** La animación ignora despegues de menos de 0,1 s (`_animAirTime`). Al empujarse entre pollitos parpadeaba entre suelo y aire.
- **Coyote time visible.** Al salir corriendo de un borde, el pollito se queda en pie a la altura de la plataforma durante el margen (0,25 s) y después cae; antes empezaba a caer aunque todavía pudiera saltar. No pasa si le quitan el piso. Perilla: `CoyoteHang` en `PlayerMovement`.
  - *Riesgo:* corriendo avanza unos 2 bloques sin caer, así que puede cruzar huecos chicos sin saltar.

### Patada

- **Patada a un pollito con arco y frenado suave.** El empuje externo va aparte del caminar (`_knockX`, se apaga con rozamiento) y bloquea el control lateral 0,1 s. Elevación más baja: `kickForce.y` 17,5 → 14. Antes el recorrido tenía forma de "L".
- **Un golpe por pollito y por patada.** El pollito tiene varios colliders (cuerpo, cabeza, patada) y cada uno aplicaba el impulso otra vez. **Arreglo:** `KickCollider` guarda los cuerpos ya golpeados en esa patada.
- **Patada a una pieza.** Sale rápida, se frena suave y da un saltito con lo que lleva encima (`BlockScript`, "patada con física").

### Piezas

- **Caída con aceleración** (`BlockScript`, `FallAccel` = 8). Arrancan suave, aceleran hasta un tope y aterrizan sin rebote.
- **Grupo de empuje.** **Bug:** al empujar, el `cast` también devolvía, a distancia 0, piezas que ya tocaban por el otro lado, y el grupo se armaba mal. **Arreglo:** solo cuentan los contactos realmente en la dirección del empuje.
- **Colocar corriendo y sin espera** (`PlayerBlockHandler`, `blockPlacementCD` 0,55 → 0). Hace falta estar apoyado. El solape se mide en la posición física, no en la dibujada.
  - *Bug:* la pieza parpadeaba en rojo y blanco al colocarla. **Arreglo:** usar la posición física.
- **Animación de empujar.** **Bug:** parpadeaba mientras la pieza empujada se movía, porque se adelantaba unos milímetros y el sensor de 0,1 la perdía. **Arreglo:**
  - El sensor llega más lejos mientras empujas (+0,3) y tolera fallos durante 0,15 s.
  - La animación se mantiene 0,15 s más.
  - **Estado:** mejoró. No está confirmado del todo con objetos que mueve la física, como pollitos y huevos.
- **Empujar a otro pollito.** Ahora usa la animación de empujar y va igual de lento que empujar una pieza (`PlayerMovement.CapPushSpeed`). A un pollo metálico se lo empuja al 70%.
- **Empujar durante la cuenta 3-2-1.** **Bug:** antes del "GO!" no salía la animación ni el empuje lento, porque se miraba `isOnGame`. **Arreglo:** se mira `IsAlive`.

### Huevos de ítem (`Objects/ItemCapsule.cs`)

- **Aplastado por una pieza.** Si un huevo queda con una pieza encima, se pone rojo en 1 s y se rompe sin dar ítem; lo que tenía encima cae.
- **Se rompe si te cae en la cabeza** y el ítem es para ese pollito. Antes se quedaba quieto encima. No se rompe si lo chocas de lado.
- **Icono sobre la cabeza.** **Bug:** la bomba reciclada del pool mostraba el último cuadro de su explosión. **Arreglo:** `HoldableItem.Icon` recuerda el primer sprite.

### Llanta (`Items/Tire/Tire.cs`, prefab `TireProjectile`)

- **Rebote como una pelota.** Sale por la línea que va del centro de la llanta al punto de contacto. Valores:
  - Fuerza fija 20.
  - Hacia arriba, como máximo 15.
  - De lado, con una elevación mínima de 6.
  - Si la chocas desde abajo, hacia abajo como máximo 8, con empuje lateral proporcional.
  - También rebota si ya estabas apoyado (`OnCollisionStay2D`). Un rebote por pollito cada 0,15 s.
- **Patada a la llanta.** Sale según desde dónde la pateas, medido desde el centro del círculo (`KickCollider`).
  - *Bug:* siempre salía hacia abajo a la derecha, porque el pivote de la llanta está en su esquina inferior. **Arreglo:** usar el centro del `CircleCollider2D`.
- **Se pega a las paredes otra vez.** **Bug:** se había desactivado el `BoxCollider2D` del hijo y el círculo excluye el mundo. **Arreglo:** el box está activo con `excludeLayers` = Player.

### Pollo metálico

- **Valores:**
  - Dura 10 s (antes 6).
  - Patada a 1,62 veces la normal (antes 3).
  - Empuja piezas a la misma velocidad que un pollo normal (antes 1,5 veces).
- **Caer sobre una pieza le quita 1 vida** (`PlayerMovement.MetalLandingDamage`), sin importar la altura. El mínimo de 1,5 solo descarta los saltitos de milímetros de la física.
- **Su patada quita 2 vidas a una pieza.**
- **Recibe el 15% de una patada** y hace la animación de golpe. El GDD dice inmune. Si quien patea también es metálico, la patada queda como entre dos pollos normales.
- **Reactivarlo solo renueva el tiempo.** **Bug:** al agarrar otro pollo metálico con el estado activo, se quedaba la skin pero sin el efecto. **Arreglo:** en `MetalChickenState.Activate`.

### Bomba (`Items/Bomb/BombItem.cs`)

- **Círculo punteado rojo** con el radio de la explosión, desde que se pega y también en el aire tras una patada, porque puede explotar en pleno vuelo.
- **Patearla es como patear una pelota.** Sale con la patada, cae por la gravedad y se vuelve a pegar a lo primero que toca. Al principio de la patada, durante 0,12 s, no se pega a la superficie de la que sale.
- **Bug:** a veces empujaba al pollito en vez de matarlo. **Diagnóstico:** se miraba `PlayerController` en el **collider** tocado. Si el primero dentro del radio era un hijo (cabeza, patada), caía en la rama de empujar y, como el cuerpo ya estaba contado, no moría. **Arreglo:** mirar el Rigidbody.

### Doble salto

- Dura 10 s (antes 6) y se ve como un **contorno brillante** alrededor del pollito, que parpadea los últimos 2 s (`DoubleJumpState.SetOutline`). Reemplaza el tinte celeste, que se confundía con otro jugador. El óvalo se dibuja por código; no es arte final.

### POW (`Items/Pow/PowSequence.cs`)

- Después del sacudón del golpe, la cámara tiembla suave y se va apagando hasta que terminan los 2,5 s del aturdimiento.
- **No aturde al pollo metálico.**

### Súper patada (rediseño)

- **Se carga manteniendo la patada.** Apretar empieza a cargar; la patada sale al **soltar** (`PlayerInputHandler.OnKickReleased`, `PlayerController.HandleKickReleased`). Barra sobre la cabeza en `SuperKickState`, que se llena en 3,5 s (`ChargeSeconds`):
  - **Menos de la mitad:** patada normal.
  - **Media barra o más (naranja):** empuja como una patada normal, noquea 1,25 s (la mitad del POW) y rompe la pieza de un golpe.
  - **Llena (roja):** mata. Con las piezas hace lo mismo que media barra.
  - **Contra un pollo metálico:** ni lo aturde ni lo mata. Desde media barra lo empuja como una patada normal a un pollo normal; con menos, recibe el empujoncito de siempre.
  - Se puede volver a cargar mientras dure el estado: 15 s (antes 5).
- **Desde media barra corre un 33% más lento**, hasta que suelta la patada o se acaba el ítem, para que los rivales tengan más chance de escapar. En el aire también avanza menos; la altura del salto no cambia. Perilla: `HalfChargeSpeed` en `SuperKickState` (usa `PlayerMovement.ChargeSpeedMultiplier`, que se multiplica con el bono de la papa caliente).
- **Bug:** a media barra el noqueo borraba el empujón, porque `StunState` frena en seco. **Arreglo:** aplicar el aturdimiento antes del impulso.
- **Estado:** con el estado activo, hasta un toque rápido sale al soltar, un instante más tarde que una patada normal.

### Papa caliente

- **Ahora sigue el GDD.** La explosión elimina a todos los pollitos dentro del radio, salvo el metálico. Antes solo los empujaba; `Docs/items-implementacion.md` todavía dice "no letal". La papa se devuelve al instante: la espera entre pases bajó de 0,5 s a 0,05 s, solo para que dos patadas en el mismo instante no la hagan rebotar.
- Un pollito cuenta una sola vez aunque tenga varios colliders dentro del radio.
- **Contador de segundos** rojo junto a la papa, los dos centrados sobre la cabeza (`HotPotatoVisual.SetCountdown`).
- **Velocidad +20%** (antes +30%).

### Moco (pendiente de revisar su diseño; faltan assets)

- **Sin tope de tiempo.** Antes se soltaba solo a los 2 s.
- **Vida 7.** Moverse, saltar o patear quitan 1 cada uno; antes moverse no contaba.
- **La patada de otro pollito** ya no lo suelta de golpe: cuenta como una pulsación más.
- **El pollo metálico también queda pegado**, pero cada pulsación suya quita 2 (`MetalStruggle`): se suelta en 4. La patada de otro pollito le quita 1, como a cualquiera.
- **Barra de vida** sobre la cabeza, dividida en 7 partes (`MocoStuckState.LateUpdate`).

### Yunque

- **El pollo metálico rebota hacia un costado** con la misma fuerza que en la llanta (20, con elevación de 6), en vez de volver por donde venía. Si le cae al centro, sale hacia el lado al que mira (`AnvilFall`, `MetalBounce`).
- **Bug:** no mataba a un pollito que estuviera por encima de la cámara. **Arreglo:** aparece por encima del pollito más alto (`AnvilPickup.Apply`).

### Otros

- La tecla **E** confirma en los menús (`MenuInputActions`, `MenuInputRouter`).

---

## [SANDBOX] Área de pruebas — no copiar al juego

Se activa al darle **Play directo en `Main_Level`** (solo en el editor, sin pasar por el Lobby). Rompe reglas a propósito.

| Qué hace | Dónde | Cómo se apaga |
|---|---|---|
| P1 con mando (o teclado) sin Lobby, más un muñeco P2 quieto al centro (mando virtual `DummyPad`) | `Manager/PlayersManager.cs` (`Start`, `Seat`) | Entrar desde el Lobby |
| Nadie suma rondas ni sale el marcador (`PlayersManager.IsSandbox`) | `Manager/GameManager.cs` (`DoWin`, `CheckWinner`) | Entrar desde el Lobby |
| Cámara congelada | `Camera/CinemachineVerticalRig2D.cs`, `freezeCameraForTesting` | Desmarcar en el Inspector |
| Un huevo al instante, abajo a la izquierda; al romperlo sale otro | `Items/HorizontalSpawner.cs`, `testCapsuleAtCenter` | Desmarcar |
| (Apagado) cae un solo huevo a los 3 s | `HorizontalSpawner.cs`, `fallingCapsuleOnce` | — |
| (Apagado) solo salen ciertos ítems, por turnos | `SOs/ItemsPoolSO.cs`, lista `SandboxItems` (hoy vacía = reparto normal) | Dejar la lista vacía |
| (Apagado) muñeco metálico para siempre (`ForeverMetal`) | `MetalChickenPickup.cs` + `PlayersManager.Seat` | — |
| (Apagado) torre fija con el muñeco paseando encima (`BuildSandboxTower`, `SandboxDummyPatrol`) | `PlayersManager.cs` | — |
| `PlayerInputHandler.ScriptedMove`: movimiento por código para el muñeco | `Player/PlayerInputHandler.cs` | Solo lo usa el sandbox |

---

## Pendiente o sin confirmar

- Parpadeo de la animación de empujar cuando lo empujado lo mueve la física (pollitos, huevos).
- Moco: falta revisar su diseño y los assets.
- `Docs/items-implementacion.md` está desactualizado respecto a todo lo anterior.
