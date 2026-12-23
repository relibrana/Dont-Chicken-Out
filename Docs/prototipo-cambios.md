# Prototipo de diseño — registro de cambios para programación

Rama de prototipo de diseño de Mateo. No va a `main` tal cual: es un prototipo jugable para que programación vea **cómo tiene que sentirse** cada cosa y escriba el código de verdad.

**Cómo leer esto**

- **Se priorizó la velocidad sobre la calidad del código.** Los arreglos son rápidos, a veces parches. Pueden fallar en casos no probados o romper algo más adelante. Úsalos como **diagnóstico** del problema y como una solución posible, no como la solución final.
- Cada cambio está marcado en el código con un comentario `// Prototipo: ...`. Los del área de pruebas dicen `// Prototipo (sandbox): ...`. Buscar `Prototipo` en `Assets/Scripts` da el mapa completo.
- Lo marcado **[SANDBOX]** es solo para probar rápido. **No copiarlo al juego.**
- Nada de esto se probó con tests. Se probó jugando, en el sandbox de `Main_Level`.
- Lo que cambia el diseño respecto al GDD también está en la sección "Deuda de documentación" del doc de feedback de Mateo.

---

## Rama `2026-12-22-experimental` (desde `2026-12-18`, 5d404a5)

Experimentos de diseño: pueden quedarse o no. Todo va en el commit de este registro. **Estado: compila; falta confirmar jugando los casos de cada "Riesgo".**

1. **Las piezas se adaptan al colocarlas.**
   - Estando apoyado, la pieza siempre se puede poner. Las unidades que chocan (pieza, pared, piso, huevo, pollito) salen en rojo y no se ponen; el resto sí. Si chocan todas, se rechaza como antes. En salto no se puede.
   - *Dónde:* `Player/PlayerBlockHandler.cs` (`TryPlaceBlock`, `UpdateBlockAvailability`), `Objects/HoldableItem.cs` (`blockedCells`, pinta el rojo), `Objects/BlockScript.cs` (`AnimateAppearRoutine`).
   - *Riesgo:* no hay margen, un roce mínimo ya descarta la unidad. La pieza sigue siendo un solo cuerpo aunque queden unidades separadas.
2. **Cabezazo tipo Mario.**
   - Saltar contra una pieza desde abajo le quita 1 vida, igual que una patada: a los 3 golpes se rompe entera (patadas y cabezazos suman). El pollito rebota hacia abajo. Un golpe por salto, y solo subiendo por un salto propio (no si le cae una pieza ni si sube lanzado por una patada o la llanta).
   - Antes ya quitaba 1 vida, pero el detector era más ancho que la cabeza, contaba al rozar de lado y el pollito no rebotaba.
   - *Probado y descartado por ahora:* romper solo la unidad golpeada, de 1 golpe y luego de 2.
   - *Dónde:* `Player/PlayerMovement.cs` (`BreakBlockWithHead`), `Player/HeadCollider.cs` (ya solo rompe huevos).
3. **Borde del color del pollito.**
   - Cada pieza ya colocada lleva un halo suave por dentro de su silueta entera, con el color de quien la puso. Se funde con la paja y deja ver el contorno oscuro del dibujo. En la mano no sale; aparece junto con la pieza al colocarla y ya no se quita. Si pierde una unidad, rodea lo que queda.
   - *Dónde:* `Objects/BlockScript.cs` (`DrawOutline`; el aspecto se ajusta con las constantes `Rim...`, sobre todo `RimAlpha` = intensidad y `RimEnd` = ancho), `Controllers/PlayerController.cs` (`TagColor`).
   - *Riesgo:* el halo se genera por código, no es arte final. La medida del cuadro está fija al sprite actual de la paja.
4. **Ruleta de ítems tipo Mario Kart.**
   - Romper un huevo ya no da el ítem al momento. Arriba de la pantalla cada jugador tiene una casilla ("P1" + icono): los iconos giran 1,8 s, frenan en el que toca y queda guardado. **Todos los ítems se activan con el botón de ítem**, también los que eran automáticos (súper patada, doble salto, pollo metálico, papa caliente y yunque). Con un ítem guardado o girando, el huevo se rompe igual y el nuevo se pierde (como antes). Al morir o reiniciar la ronda se pierde.
   - Qué ítem toca se decide al romper el huevo, con los mismos pesos por tercio; la ruleta solo lo muestra.
   - *Dónde:* `UI/ItemRouletteHUD.cs` (nuevo, dibuja; se crea solo, no hay que montar nada en la escena), `Player/PlayerItemSlot.cs` (`TryGive`, `TryUse`; `SpinSeconds`, `SpinSteps`), `Objects/ItemCapsule.cs`, `SOs/ItemsPoolSO.cs` + `SOs/ItemsPool.asset` (icono de cada ítem y tabla de fondo), `Controllers/ChickenSkin.cs` (`PartSprite`).
   - *Bug arreglado de paso:* el ítem guardado seguía libre en el pool y podía salirle a otro jugador. Ahora se guarda el prefab y el objeto se saca al usarlo.
   - *Falta arte:* súper patada, doble salto y pollo metálico usan partes del pollito como icono provisional (pierna, bota de salto, casco). El teleport usa el hueco.
5. **Puñetazo en vez de patada (solo la animación).** *(Después del commit `ae58e4d`.)*
   - El botón de patear ahora se ve como un puñetazo: el pollito toma impulso, da un paso adelante y estira el ala hasta la zona de golpe. **La mecánica no cambia:** misma zona, fuerza, daño, espera y momento del golpe (de 0,083 a 0,25 s).
   - El ala se estira a propósito (escala del hueso), para que el puño llegue casi al final de la zona de golpe. La pierna solo llegaba a la cuarta parte.
   - *Dónde:* `Sprites/NewArt/Anim_Punch.anim` (nueva) y `Con_Player.controller` (el estado `Anim_Kick` ahora usa ese clip; el nombre del estado no cambia, así que no hay código tocado). `Anim_Kick.anim` de Arte está intacta.
   - *Volver a la patada:* en el Animator, poner `Anim_Kick` como Motion del estado `Anim_Kick`.
   - *Riesgo:* hecha fuera de Unity y sin probar en juego. También se ve en el Lobby (mismo Animator). El sonido sigue siendo el de la patada. La súper patada y el pollo metálico usan este mismo golpe; revisar cómo se estira la pieza metálica del ala. Es provisional: la versión final la hace Arte.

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
- **Caer sobre una pieza le quita 1 vida** (`PlayerMovement.MetalLandingDamage`), si cae a 5 o más.
- **Su patada quita 2 vidas a una pieza.**
- **Recibe el 15% de una patada** y hace la animación de golpe. El GDD dice inmune. Si quien patea también es metálico, la patada queda como entre dos pollos normales.
- **Reactivarlo solo renueva el tiempo.** **Bug:** al agarrar otro pollo metálico con el estado activo, se quedaba la skin pero sin el efecto. **Arreglo:** en `MetalChickenState.Activate`.

### Bomba (`Items/Bomb/BombItem.cs`)

- **Círculo punteado rojo** con el radio de la explosión, mientras está pegada o se desliza.
- **Patearla es como patear una pelota.** Sale con la patada, cae por la gravedad y se vuelve a pegar a lo primero que toca. Al principio de la patada, durante 0,12 s, no se pega a la superficie de la que sale.
- **Bug:** a veces empujaba al pollito en vez de matarlo. **Diagnóstico:** se miraba `PlayerController` en el **collider** tocado. Si el primero dentro del radio era un hijo (cabeza, patada), caía en la rama de empujar y, como el cuerpo ya estaba contado, no moría. **Arreglo:** mirar el Rigidbody.

### Doble salto

- Dura 10 s (antes 6) y el tinte parpadea los últimos 2 s (`DoubleJumpState.OnRender`).

### POW (`Items/Pow/PowSequence.cs`)

- Después del sacudón del golpe, la cámara tiembla suave durante los 2,5 s del aturdimiento.

### Súper patada (rediseño)

- **Se carga manteniendo la patada.** Apretar empieza a cargar; la patada sale al **soltar** (`PlayerInputHandler.OnKickReleased`, `PlayerController.HandleKickReleased`). Barra sobre la cabeza en `SuperKickState`, que se llena en 1,5 s:
  - **Menos de la mitad:** patada normal.
  - **Media barra o más (naranja):** empuja como una patada normal, noquea 1,25 s (la mitad del POW) y rompe la pieza de un golpe.
  - **Llena (roja):** mata. Con las piezas hace lo mismo que media barra.
  - Se puede volver a cargar mientras dure el estado: 7,5 s (antes 5).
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
- **Barra de vida** sobre la cabeza, dividida en 7 partes (`MocoStuckState.LateUpdate`).

### Yunque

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
