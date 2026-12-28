# CPU (jugadores controlados por la máquina)

Sale en todas las builds, demo incluida, desde el 28 dic 2026 (`MatchSetup.CpuAllowed`: ponerlo en `false` la quita junto con el marco del anfitrión). Empezar una partida solo, sin CPU, sigue siendo cosa del editor y de las builds de desarrollo. Plan acordado el 18 dic 2026 con Andrés.

## Cómo meter una CPU

En el Gallinero, cuando el anfitrión está listo aparece un **marco de su color** alrededor de su cuarto. Lo mueve a los demás cuartos con los mismos botones de siempre:

| Marco en… | Moverse | Seleccionar (A · E · Shift Der.) | Volver (B · Esc · Enter) |
|---|---|---|---|
| Su cuarto | Cambia de cuarto | ¡A jugar! | Cancela su listo |
| Cuarto vacío | Cambia de cuarto | Añade una CPU **en ese cuarto** y pasa a elegir su nivel | Vuelve a su cuarto |
| Cuarto de una CPU | Cambia de cuarto | Cambia su nivel | Vuelve a su cuarto |
| CPU eligiendo nivel | Izq./der.: nivel 1–5 | ¡Listo! | Quita la CPU |

- Moverse: stick o cruceta, WASD o flechas. En mando, **Start** empieza la partida con el marco en cualquier cuarto (si se está eligiendo un nivel, lo confirma).
- El letrero de la CPU muestra su nivel con cinco rombos. Mientras se elige no está lista, así que no se puede empezar a medias.
- Con el anfitrión listo y nadie más, abajo se lee «Muévete para añadir una CPU» (`CoopLobby.addCpuPrompt`). En el editor no sale, porque ahí uno solo ya puede empezar.
- Una CPU cuenta para el mínimo de jugadores y nunca es anfitriona. En la arena su etiqueta es `CPU N · NvX`.
- El marco y el letrero los construye `LobbyRoom` al vuelo con la tabla y la fuente del propio cuarto: no hay que regenerar la escena `Lobby`. Los textos se cambian en `CoopLobby`. A futuro, «Invitar» iría en el mismo sitio que «Añadir CPU».

## Arquitectura (`Assets/Scripts/AI/`)

Tres capas, en `CpuBrain` (partido en cuatro archivos: `CpuBrain.cs` subir y moverse, `CpuBrain.Fight.cs` rivales, huevos y peligros, `CpuBrain.Hunt.cs` pasar la papa caliente, `CpuBrain.Items.cs` su ítem):

1. **Sentidos:** solo lo que ve un humano. Altura de los pies en pantalla (0 = borde inferior), posición frente al rival más alto (atrás / igualado / adelante, banda de ±2 u) y el terreno.
   - **Mapa compartido (`CpuTerrain`):** la pantalla en columnas de 0,25 u; cada columna lista las superficies donde cabe un pollo y el hueco libre encima. Se escanea como mucho cada 0,1 s, la primera CPU que pregunta, y todas razonan sobre el mismo mapa. Solo cuenta lo sólido y quieto: suelo, paredes y piezas colocadas que no estén cayendo. Cada columna mira una franja de 0,08 u y no una línea: entre los bloques de una pieza hay una rendija de 0,02 u, y una línea que cayera justo ahí veía un precipicio en medio de la torre (la CPU se quedaba clavada encima).
   - **Lo que hay en juego (`CpuItems`):** igual de compartido, cada 0,1 s: huevos y dónde van a caer, zonas de peligro (radio de la bomba, columna del yunque, alrededores de quien carga una súper patada, piezas con moco) y llantas.
2. **Intenciones** (*utility AI*, `CpuIntents.cs`): cada intención propone las cosas que podría hacer desde ahí y gana la opción con más puntos. Todas usan la misma moneda (**unidades de altura − coste × segundos**), así que pelear o ir por un huevo solo ocurre si vale más que la altura que cuesta. Para añadir una, subclase de `CpuIntent` y meterla en la lista de `CpuBrain`.
3. **Motor:** convierte el plan en botones de `PlayerInputHandler` (`CpuSetHeld`, `CpuPressJump`, `CpuPressPlaceBlock`…). Es el mismo camino que un mando, así que movimiento, colocar y patadas funcionan igual, y para el netcode la CPU es solo input.

`PlayersManager.SeatCpu` crea la CPU con el mismo prefab que un humano, dentro de un contenedor inactivo, con `PlayerInput` apagado y el input en modo CPU antes de despertar (si no, se quedaría con un mando libre o con el teclado).

## Intenciones

| Intención | Cuándo | Qué hace |
|---|---|---|
| Esquivar | Está al alcance de una bomba, bajo un yunque o cerca de un rival con la súper patada cargada, y se ha dado cuenta | Sale caminando por su suelo o salta a otro |
| Trepar | Siempre | Lo mejor entre saltar a un saliente y colocar su pieza y subirse; si nada sirve, abrirse paso (ver abajo) |
| Escapar | Es Trepar con los pies por debajo de `dangerHeight` | Lo mismo con más prisa, sin equivocarse de objetivo, sin pelear y sin ir a por huevos |
| Atacar | Fuera de peligro, con pausas de 1,6 s (muy agresivo) a 6 s entre ataques | Patear a un rival o usar piezas contra él (ver abajo) |
| Huevo | Fuera de peligro, a 8 u o menos | Ir a romperlo. "Huevo" = cápsula de ítem |

### Rivales

Todo se multiplica por la `aggression` del nivel. Según cómo vaya:

| Va… | Patada a un pollo | Pieza que lo sostiene | Pieza empujada contra él | Soltarle su pieza encima |
|---|---|---|---|---|
| Atrás | poco | **mucho** | poco | no |
| Igualado | **mucho** (compite con trepar) | normal | normal | no |
| Adelante | normal | poco | **mucho** | **sí** |

- **Patada:** va hasta él por su suelo, o de un salto si está en otra plataforma; vale más si detrás del rival no hay suelo. Persigue un poco, nunca se tira de su plataforma, y ve al rival con su tiempo de reacción: un nivel bajo patea donde *estaba*. No van varias CPUs a la vez a por el mismo pollo si tienen algo mejor que hacer.
- **De paso:** si un rival o un huevo le queda justo delante mientras hace otra cosa, puede patearlo sin cambiar de plan.
- No patea al pollo metálico (apenas se mueve) ni al que está pegado en moco (lo soltaría).
- **Súper patada activa:** atacar pasa por delante de casi todo. Mantiene la patada para cargar mientras se acerca o trepa y suelta al tener al rival delante, con media barra (aturde) o llena (mata); a más nivel, más a menudo espera a la llena. Mientras carga no da patadas de paso; si tiene que huir, suelta lo que lleve desde media barra.
- **Papa caliente en la mano** (mira el reloj, que todos ven en el pulso):
  - **Con tiempo:** sigue trepando con la velocidad extra, sin alejarse mucho de los demás, y solo la pasa si tiene a alguien a mano (5 u).
  - **Con poco tiempo:** lo suelta todo y persigue hasta el final (`CpuBrain.Hunt.cs`, en F3 "Pasar la papa"). Empieza cuando quedan 4 s (nivel 5), 5,8 s (nivel 3) o casi desde el principio (nivel 1), y un poco antes si todos están lejos (`PassSecondsLow`/`PassSecondsTop`).
  - **Si solo queda un rival y se la devuelve de una patada,** va a por él al momento, tenga el tiempo que tenga: no hay nadie más a quien pasársela. Con más jugadores no: medido, no compensa.
  - Si cae sobre la cabeza del rival se baja a un lado y patea al caer.
  - **Guardarla a propósito hasta el final no conviene:** medido contra pasarla cuanto antes, gana el 42 % y muere más por papa.

**Cómo persigue (rehecho tras la prueba del 24 dic).** Antes solo sabía atacar a alguien quieto en un suelo al que llegara de un salto. Con el rival en el aire, muy por debajo o en la franja baja se quedaba sin opción de atacar y volvía a trepar hasta explotar. Ahora, mientras toca pasarla:

- Todo se puntúa por **cuántos segundos la acerca al rival**; la altura no vale nada.
- Del rival usa **el suelo donde está o donde va a caer**, no dónde está en el aire: saltar sin parar ya no la despista.
- Baja a por él hasta 9 u, dejándose caer por el borde (más rápido que saltar), pero no por debajo del borde de la pantalla.
- Si no llega a su lado de una vez, **busca la ruta entera** por los suelos que se ven en pantalla (Dijkstra desde el rival hacia atrás, en segundos) y da el primer salto; al caer vuelve a mirar. Con solo "el suelo que más la acerque" daba vueltas entre tres repisas cuando había que bajar primero para subir por el otro lado. Los saltos de la ruta son estimados; el que va a dar se simula como siempre. Volver a un suelo que acaba de dejar cuesta 2 s más.
- Si le salta por encima, salta a por él y patea en el aire. Si se le sube a la cabeza, se quita de debajo.
- Si hay una torre en medio, construye para pasarla.

### Huevos

Camina o salta hasta quedar al lado y lo patea. Si cayó en lo alto de una torre sin sitio al lado, salta junto a ella y lo patea en el aire. Si todavía está cayendo sigue a lo suyo, va a donde caerá con el tiempo justo y salta a por él en cuanto lo alcanza (antes lo esperaba debajo sin hacer nada). Vale menos si ya tiene un ítem guardado (el nuevo se perdería) o si un rival está claramente más cerca.

### Peligros

Cada peligro nuevo lo nota o no según la `caution` del nivel, una sola vez y tras su reacción; el que lanza ella misma lo nota siempre. Al notarlo suelta lo que hacía y sale; si está en el aire, se aparta. Además evita aterrizar en un peligro, en moco o chocar con una llanta, se aleja de quien lleva la papa y **salta justo antes de que estalle el POW**.

**Súper patada de otro (28 dic):** cuando la barra de un rival pasa del 60 % (va camino de la roja, la que mata), sus alrededores son peligro: 3,4 u a cada lado, 1,7 por debajo y 0,9 por encima, así que basta con subirse a un escalón. Constantes en `CpuItems` (`BarSeen`, `KickHalfWidth`…). Medido con mitad de CPUs esquivando y mitad no, niveles 4 y 5, dando súper patadas a propósito cada 5 s (214 rondas): mueren así 41 de las que esquivan y 60 de las que no. En la partida entera no se nota: duran lo mismo. Se probó una zona de 4,4 u y no compensa: ganan menos.

### Su ítem (`PlayerItemSlot`)

Sigue trepando y cada 0,15 s mira si es buen momento:

| Ítem | Lo usa cuando… |
|---|---|
| Bomba, llanta, moco | Simula el tiro con el arco real: si le da a alguien, lanza. La bomba solo si acaba cerca de un rival y a más de 3,3 u de ella, contando que rebota en los pollos. Si es mejor hacia el otro lado, se gira |
| POW | Está en el suelo, alto en pantalla y sin prisa. Salta para librarse del suyo |
| Teleporte | Va claramente por detrás y está en peligro, atascada o cayendo. Nunca si va primera (la bajaría), en ningún nivel, ni si llegaría junto a una bomba o un yunque, salvo que esté huyendo de abajo. Del nivel 3 al 5, con la papa y sin nadie cerca, lo guarda para llegar a un rival y pasársela, aunque sea bajando |

A los 6 s de tenerlo acepta un uso peor con tal de liberar el hueco. Con `itemSkill` bajo lo gasta pronto y sin mirar.

### Cómo decide subir (rehecho tras la prueba del 18 dic)

En cada decisión, con los pies en el suelo, compara todas sus formas de subir con una sola puntuación: **altura ganada − coste × segundos que tarda** (coste 0,8/s trepando, 1,4/s huyendo) − penalización por gente:

- **Saltar a un saliente.** Salientes = columnas seguidas a la misma altura donde cabe el pollo, entre 0,6 u y su altura de salto (3,5 u). Apunta un poco dentro del extremo más cercano. Antes de elegirlo **simula el salto** con los valores reales del pollo (`PlatformerValuesSO`, progresión, ítems): carrerilla por su suelo sin huecos ni escalones, arco completo, se desliza por las paredes que roza, choca con techos. Solo se queda con saltos que aterrizan en el objetivo. Prueba varios puntos de despegue (1,2 / 1,8 / 0,6 / 2,5 / 3,2 u antes del objetivo y, para huecos anchos, el final de su suelo). Acelera y frena con la misma fórmula que `PlayerMovement`, y cuenta dónde se detiene, no solo dónde toca.
- **Apurar el borde.** Para un escalón un pelo por encima de su salto (desde dic 2026 salta 3,36 u y uno de 3 bloques ya le entra). Como hace un jugador, llega pegado al canto, los pies lo tocan y salta otra vez desde ahí (penalización 0,4).
- **Colocar su pieza y subirse.** Predice dónde caerá la pieza (la vista previa, reflejada si mira al otro lado, cae recta hasta apoyarse) y qué escalón deja, y simula subirse. Lo prueba quieto y desde varios sitios de su suelo (±0,5, 1, 1,5 y 2,5 u), mirando a cada lado: en lo alto de una torre estrecha solo colocando desde el borde correcto la pieza cae encima y no al vacío. Bonus +0,4: usar una pieza es casi gratis, la siguiente llega en unos 0,7 s. Llega a su sitio ya mirando al lado correcto (girarse con un toque en el canto la tiraba) y justo antes de colocar comprueba que desde donde se ha parado sigue siendo un escalón. Tras colocar espera a que la pieza se pose y vuelve a mirar con la geometría real; si la ve caer por debajo de donde tenía que quedar el escalón, no espera más.

#### Si no hay forma de subir: abrirse paso (rehecho tras la prueba del 21 dic)

Nunca se queda parada esperando. Si no ve salida, o lleva más de 2,5 s sin ganar altura, añade estas opciones (puntúan por debajo de un ascenso normal; patada y cabezazo suben cuanto más tiempo lleva atascada):

- **Soltar la pieza.** Si no le sirve de escalón la coloca igual, donde menos estorbe y sin tapiarse. Antes se la quedaba en la mano y, sin pieza nueva, no volvía a tener opciones: era el peor atasco del vídeo.
- **Patear** la pieza de al lado (hasta 3, su vida), acercándose si hace falta, o al pollo que le corta el paso. Evita romper la pieza que pisa.
- **Cabezazos** a la pieza de encima, si hay altura para tomar impulso (con el techo pegado a la cabeza el salto no hace daño).
- **Irse a otro sitio:** bajar a un saliente con más espacio, o caminar por su suelo lejos de los demás.
- **A la desesperada:** si no queda ninguna, salta y patea hacia el lado abierto.

**Si la empujan o patean** suelta el plan que tenía, en el aire busca el suelo más alto al que aún llega (planeando si está lejos; si tiene que pasar la papa, el más cercano al rival) y nada más caer vuelve a pensar. Antes gastaba el turno de pensar en el aire y al caer se quedaba quieta hasta el siguiente (0,65 s en el nivel 3, 1,6 s en el 1). En el moco, aporrea la patada para soltarse.

Gente: −1,5 si hay un pollo en ese sitio, −1 si otra CPU va hacia ahí (así no se amontonan en el mismo escalón), −3 si falló ahí hace menos de 3 s.

Para no cambiar de idea a cada rato, un plan nuevo tiene que superar al que está haciendo por 0,5. Si un plan no sale (cae fuera, se atasca 0,4 s, no cabe la pieza, tarda más de lo esperado), lo marca y vuelve a pensar. Lo que sigue a algo que hizo él mismo (aterrizar, colocar) solo tarda una fracción de la reacción.

Las simulaciones están limitadas a 24 por tick entre todas las CPUs, para que una decisión nunca dé un tirón. Si una se queda sin cupo sigue en el tick siguiente; no lo confunde con "no hay salida".

## Niveles

Cada nivel mueve todas las perillas a la vez. Tabla en `CpuLevels.Defaults`; para ajustar sin tocar código: Create > Don't Chicken Out > CPU Tuning y asignarlo a `PlayersManager.cpuTuning`.

| Nivel | Reacción | Replantea | Error al despegar | Se equivoca | Duda al colocar | Huye por debajo de | Agresividad | Cautela | Ítems |
|---|---|---|---|---|---|---|---|---|---|
| 1 | 0,5 s | 1,6 s | ±0,48 u | 45 % | 0,75 s | 18 % de la pantalla | 0,1 | 0,35 | 0,1 |
| 2 | 0,36 s | 1 s | ±0,33 u | 30 % | 0,5 s | 22 % | 0,3 | 0,55 | 0,35 |
| 3 | 0,25 s | 0,65 s | ±0,21 u | 18 % | 0,36 s | 25 % | 0,5 | 0,75 | 0,6 |
| 4 | 0,13 s | 0,4 s | ±0,11 u | 6 % | 0,15 s | 23 % | 0,7 | 0,9 | 0,85 |
| 5 | 0,06 s | 0,25 s | ±0,03 u | 0 % | 0,03 s | 22 % | 0,9 | 1 | 1 |

Además: lo que tarda en seguir con lo que él mismo provocó (`reflexFactor`, fracción de la reacción), retraso al saltar y saltos cortos por error.

Los valores de la tabla son del 23 dic.

**Medido con el juego actual (28 dic, después de integrar a Mateo).** Build normal del juego sin pantalla, dos CPUs de un nivel contra dos del siguiente, en `Main_Level`. Rondas que gana el nivel superior (al azar sería 50 %):

| Pareja | Gana el superior | Rondas |
|---|---|---|
| 2 contra 1 | 60 % | 201 |
| 3 contra 2 | 64 % | 219 |
| 4 contra 3 | 63 % | 171 |
| 5 contra 4 | 61 % | 226 |

- **El 2 y el 3 no eran casi iguales**, como decía el banco: fue azar de una muestra corta. Se probó a separarlos más (bajar el 2, subir el 3 y el 4) y no mejoró: 63 % en 393 rondas, contra el 64 % de los valores de siempre. Se dejaron como estaban.
- **Hacen falta unas 200 rondas por pareja.** Con los mismos valores, el 4 contra el 3 dio 66 % en una tanda de 148 y 52 % en otra de 112.

### Mediciones antiguas (antes de la rama de Mateo)

- **Banco de simulación aparte** (física simplificada, no el juego), 80 rondas por pareja. Con huevos cada 6 s, que es el ritmo de `Main_Level`, el nivel superior gana al inmediato inferior: 2 contra 1, 70 %; 3 contra 2, 54 %; 4 contra 3, 61 %; 5 contra 4, 58 %. A dos niveles de distancia: 3 contra 1, 64 %; 5 contra 3, 71 %. Con pocos huevos (cada 22 s): 76, 53, 55 y 68 %.
- **Unity de verdad** (23 dic, copia del proyecto, 4 CPUs de niveles mezclados, 23 rondas): el 5 gana 14; el 1 gana 1 de las 14 que juega. Muestra pequeña: sirve para el orden, no para porcentajes.

**La altura de huida alta perjudica.** Con 36 % el nivel 5 apenas le ganaba al 3 (58 %): pasaba demasiado rato huyendo, que es dar pasos cortos y no pelear. Con 20 % ganaba el 74 %.

**Ojo con el asset de tuning:** `SOs/CpuTuning.asset` (asignado en `PlayersManager` del objeto GameManager) manda sobre la tabla del código. Cambiar la tabla después no lo cambia (el 23 dic se igualaron los dos). Si se añade un campo nuevo a los niveles hay que rellenarlo también en el asset, o valdrá 0.

## Depurar

**F3** (o L3+R3), el mismo que el panel de rendimiento: encima de cada CPU sale un cartel `NvX · intención` con lo que está haciendo ("corre a saltar", "construir: va a su sitio", "espera que caiga su pieza", "patea para salir", "suelta la pieza", "apura el borde", "a por un rival", "patea la pieza de un rival", "salta a por el huevo", "se aparta en el aire", "salta el POW"…), una **X** del color del pollo en su objetivo y una **^** donde va a despegar. Funciona en cualquier build, igual que el panel.

En el editor, con Gizmos: una línea de los pies al despegue y del despegue al objetivo (cian = activo, gris = todavía reaccionando).

## Pendiente

- **Encerrar a propósito:** empuja piezas contra un rival y le suelta la suya encima, pero no planea una jaula con varias piezas.
- No patea de vuelta una bomba ni aprovecha las llantas para rebotar.
- **Por debajo de 50 FPS juega peor.** Medido: con menos cuadros que ticks las CPUs casi no suben. Probable causa: la vista previa de la pieza se actualiza una vez por cuadro (`PlayerBlockHandler.Update`). Sin arreglar.
- Junto a una llanta a veces se queda sin opciones y da saltos "a la desesperada".
- **Trepando** planifica un salto cada vez: no encadena rutas largas (solo busca ruta para pasar la papa). Baja o cruza a otra plataforma solo cuando se atasca.
- Solo planea para salvarse si la tiran, no para llegar más lejos en un salto normal.
- Los niveles 1–3 todavía pasan ratos sin ganar altura con mucha gente encima (caídas y empujones).
