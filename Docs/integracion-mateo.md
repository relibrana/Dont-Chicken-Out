# Integrar la rama de Mateo (`2026-12-18`)

Revisión del 22 dic 2026. La rama son dos commits de Mateo (14abffb y 5d404a5) sobre a11a968: 36 archivos. Su propio registro está en la rama, en `Docs/prototipo-cambios.md`.

Es un prototipo de diseño y Mateo avisa de que no va a `main` tal cual. Esta lista sale de leer el código y de simular la fusión. **No se ha jugado ni compilado nada de la rama.**

## 1. Preguntar antes de integrar

Mateo es design lead, así que la rama ya es lo que él propone. Falta confirmar con él y con Liliana lo que contradice el GDD o anula algo que ya funciona.

**Bloquean el movimiento y las piezas:**

1. **Salto de 3 a 3,5 bloques.** Da más margen contra la cámara y permite subir a sitios que hoy no se alcanzan. ¿Es el valor definitivo?
2. **Colocar sin espera** (0,55 s → 0). La progresión acorta esa espera ronda a ronda, y con 0 ya no hay nada que acortar: la variable "cadencia de colocación" deja de hacer efecto. ¿Se quita del listón o se deja una espera pequeña?
3. **Caída de piezas con aceleración fija.** Pasa lo mismo: el código nuevo anula la gravedad de la pieza, que es lo que sube la progresión, así que "caída de bloque" deja de hacer efecto. Propuesta: multiplicar la aceleración y el tope nuevos por esa variable.

**Ítems, se pueden responder después:**

4. **Papa caliente letal** para todos los que estén en el radio. Hoy solo empuja.
5. **Súper patada con carga.** En la rama puedes moverte mientras cargas; el GDD dice que al cargar una patada no te mueves. ¿Cuál vale?
6. **Pollo metálico** recibe el 15% de cada patada. El GDD dice que es inmune.
7. **Llanta** que rebota según dónde la tocas. El GDD dice que te devuelve por donde viniste.
8. **Moco** sin tope de tiempo, 7 pulsaciones. Mateo lo marca como pendiente de revisar.
9. **Huevo aplastado** por una pieza: se rompe en 1 s sin dar ítem.

También conviene pedirle su documento de feedback: su registro lo cita ("Deuda de documentación") y no está en el repo.

## 2. Entra

**Arreglos de bugs, sin decisión de diseño:**

- Bomba que a veces empujaba en vez de matar.
- Una patada golpeaba varias veces al mismo pollo.
- Yunque que no mataba a un pollo por encima de la cámara.
- Segundo pollo metálico que dejaba la skin sin el efecto.
- Icono de la bomba reciclada con el último cuadro de la explosión.
- Animación de empujar que parpadeaba, y empuje durante la cuenta 3-2-1.
- Grupo de empuje que incluía piezas de los lados que no tocaba mover.

**Sensación de juego, con lo que se responda arriba:**

- Movimiento: arranque y frenado separados, control en el aire y planeo más lento.
- Cuerpo del pollo con pies y cabeza planos.
- Patada con arco, y patada a pieza con deslizamiento y saltito.
- Caída de piezas con aceleración y aterrizaje sin rebote.
- Colocar corriendo. Coincide con la intención anotada en `gdd.md`.
- Empujar a otro pollo, igual de lento que empujar una pieza.

**Ítems y menús:**

- Círculo de radio en la bomba, contador de la papa, barra del moco, parpadeo del doble salto y temblor del POW.
- Duraciones nuevas: metálico 10 s, doble salto 10 s, súper patada 7,5 s.
- La tecla E confirma en los menús.

## 3. No entra (zona de pruebas)

**Las tres primeras afectan a cualquier partida, también entrando desde el Lobby.** En el código vienen activadas y no miran si es una prueba:

| Qué hace | Dónde |
|---|---|
| La cámara no sube | `CinemachineVerticalRig2D`: `freezeCameraForTesting` |
| No caen huevos: hay uno fijo abajo | `HorizontalSpawner`: `testCapsuleAtCenter`, `fallingCapsuleOnce` y lo que usan |
| Solo sale el moco | `ItemsPoolSO`: `SandboxItems` |
| Play directo en `Main_Level` con un muñeco; nadie suma rondas | `PlayersManager` (muñeco, torre, patrulla, `IsSandbox`) y `GameManager` |
| Muñeco metálico para siempre | `ForeverMetal`, en `MetalChickenPickup` |
| Movimiento por código para el muñeco | `PlayerInputHandler.ScriptedMove` |

Para practicar contra un muñeco ya sirve una CPU desde el Gallinero, y para elegir qué ítem sale, el panel de ítems de Reglas.

## 4. Choques con lo nuestro

Git no puede fusionar solo 7 zonas en 3 archivos. `PlayerController`, `PlayersManager` y `PlayerInputHandler` también cambiaron en los dos lados, pero se fusionan solos.

| Archivo | Choque | Cómo resolverlo |
|---|---|---|
| `PlayerMovement` | Suelo: nuestro "pollo encajado" y su daño del metálico al caer | Se quedan los dos. El encajado se calcula con la cápsula y hay que adaptarlo al cuerpo nuevo |
| `PlayerMovement` | Los dos esperamos 0,1 s antes de mostrar la caída | Se queda el nuestro, que además evita el sonido de aterrizaje falso |
| `PlayerBlockHandler` | Nuestro margen al colocar y su medida en la posición física | Se queda nuestro margen, medido donde él dice |
| `BlockScript` | Lo de encima: nuestro "sigue a su base" y su patada con saltito | La base recibe su patada; lo de encima la sigue y solo copia el saltito |

Hay un cuarto punto que git no avisa: nuestro corte de salto contra el techo usa la forma vieja del cuerpo y tiene que pasar a la nueva.

## 5. Fallo encontrado en la rama

**Súper patada sin espera entre golpes.** Con el ítem activo, los toques rápidos dan patadas normales tan seguidas como pulses, porque al soltar no se comprueba la espera. Se arregla comprobándola al soltar.

## 6. Qué cambia para la CPU

- **Deja de patear con la súper patada activa.** Pulsa el botón pero nunca lo suelta, y ahora la patada sale al soltar. Hay que darle el "soltar" y enseñarle a cargar.
- **Salto y velocidad los lee del pollo**, así que se adapta sola. No conoce el control en el aire nuevo y calculará algo mal los saltos.
- **Cuenta con una espera entre piezas** de 0,6 s que pasa a ser más corta: funcionará, pero más lenta de lo que podría.
- **La CPU ya pelea, va por huevos y usa ítems (23 dic).** Tiene copiado a mano el alcance de la patada (`InKickReach`, `EggInReach`, `KickStand` en `CpuBrain.Fight.cs`) el radio de bomba, yunque y llanta (`CpuItems`) y la altura a la que aparece el teleport (`TeleportRise` en `CpuBrain.Items.cs`): si su rama cambia esos tamaños hay que cambiarlos también ahí.
- Los niveles hay que volver a medirlos después de integrar, no antes.

## 7. Orden

1. Subir a `main` el trabajo de la CPU.
2. Crear una rama aparte y fusionar ahí la de Mateo, para conservar su autoría.
3. Resolver las 7 zonas y quitar la zona de pruebas.
4. Compilar y probar movimiento, cuerpo y patada.
5. Probar las piezas: empuje, patada, caída y colocación.
6. Probar los ítems uno por uno.
7. Arreglar la súper patada de la CPU y pasar a `main` avisando al equipo.

**Casos que ya arreglamos y pueden volver:**

- [ ] Pollo en un hueco más estrecho que él: puede saltar y salir.
- [ ] Caminar sobre huecos pequeños sin parpadeo de caída.
- [ ] Saltar pegado a una pared o rozando una esquina sin que se corte el salto.
- [ ] Colocar contra la pared: la pieza no desaparece y se empuja sola.
- [ ] Colocar cerca de otra pieza: se crea y la aparta.
- [ ] Empujar una base contra la pared: lo de encima no se mueve.
- [ ] Salirse de un borde caminando: se ve la caída.
