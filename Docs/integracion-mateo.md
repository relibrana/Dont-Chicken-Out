# Integración de la rama de Mateo (`2026-12-18`)

Hecha el 24 dic 2026: 9 commits sobre a11a968, fusionados con `main` (cea5f6c). El registro de Mateo queda en `Docs/prototipo-cambios.md`; aquí va qué entró, qué no y qué falta confirmar.

**Fuente de diseño:** GDD nuevo en `E:\GameDev\Raymi Games\DCO-game-design-document` (0.7.0, 23 dic). Ya recoge los cambios de esta rama, así que responde las preguntas que había pendientes: salto de 3,5, colocar sin espera, papa letal, cargar en movimiento, metálico que se mueve un poco, llanta según el contacto y huevo aplastado sin ítem.

## Qué entró

- **Movimiento:** arranque y frenado más rápidos, salto de 3,5 bloques, cuerpo con pies y cabeza planos, margen de borde visible.
- **Patada:** arco con frenado suave, un golpe por pollo y por patada; la pieza se desliza y da un saltito con lo que lleva encima.
- **Piezas:** caen acelerando y sin rebote, se colocan corriendo (siempre apoyado) y sin espera entre una y otra. Empujar a un pollo cuesta lo mismo que empujar una pieza.
- **Ítems:** todo su registro (ver `items-implementacion.md`, cambios de dic 2026).
- **Menús:** la tecla E confirma.

## Qué quedó fuera

- **Zona de pruebas:** cámara congelada, huevo fijo, muñeco, torre y movimiento por código. Para practicar sirve una CPU, y para elegir ítems el panel de Reglas.
- **Rama `2026-12-22-experimental`:** piezas adaptables, cabezazo, borde de color, ruleta de ítems y golpe de ala. En el GDD siguen como ideas pendientes.

## Decisiones al fusionar

| Dónde | Cómo quedó |
|---|---|
| Colocar cerca de otra pieza o de la pared | Nuestro margen de 0,25 que aparta a la vecina o a sí misma, medido en la posición física como hace Mateo |
| Empujar o patear una base | Lo de encima la sigue y copia el saltito; si la base no puede moverse, lo de encima tampoco |
| Pollo encajado en un hueco | Se conserva, adaptado al cuerpo nuevo |
| Mostrar la caída | La nuestra (0,1 s), que además evita el sonido de aterrizaje falso |
| Techo | Una esquina que tapa hasta 0,15 no corta el salto. Solo mira la mitad de arriba del cuerpo: si no, las piezas a los pies contaban como techo dentro de un hueco |
| Caída de piezas por ronda | La variable del listón multiplica la aceleración y el tope nuevos |
| Cadencia de colocación | Sin efecto: el GDD ya no pide espera |

**Fallos de la rama que se arreglaron:** la súper patada no respetaba la pausa entre golpes, y el yunque buscaba pollos por toda la escena. De la bomba se quitó el deslizamiento viejo, que ya no se usaba.

## CPU

- Suelta el botón de la patada y sabe cargar la súper: espera a media barra o, más a menudo cuanto mayor el nivel, a la llena. Si tiene que huir, suelta lo que lleve desde media barra.
- Simula el control en el aire, el frenado y el margen de borde nuevos.
- Se aparta de la papa de un rival cuando está por explotar, porque ahora mata.
- Desde el 28 dic se aparta de un rival con la súper patada cargada, y los cinco niveles están vueltos a medir (`Docs/cpu.md`).

## Comprobado

Con el pollo real en `Main_Level`, en una copia del proyecto y sin gráficos: saltos, bordes, huecos de 0,15 a 0,78, caídas, empujes, patadas, colocación, huevos y cada ítem con valores medidos. Partidas de cuatro CPUs (niveles 2 a 5, 24 rondas) sin errores del juego.

**Falta probar a mano:** cómo se siente, animaciones y efectos, marcador entre rondas, menús con E, mando y partida con varias personas.

**Ya pasaba antes:** saltar empujando contra una torre resta unos 0,3 bloques por el rozamiento con las piezas (sube 3,04 en vez de 3,36). Todavía alcanza un escalón de 3.

**Detalle menor:** al patear una base con otra pieza encima, a veces recorre 0,67 en vez de 0,91, porque el peso de arriba la frena al arrancar.

## No coincide con el GDD

Todo esto ya estaba en `main`; la rama no lo tocó. **No se cambió nada: hay que confirmarlo con Mateo.**

| Tema | GDD 0.7.0 | Juego |
|---|---|---|
| Margen al colocar | Cualquier solape la invalida | Hasta 0,25 se permite y aparta a la vecina (Andrés, 18 dic) |
| Fuerza de patada por fase | El impulso lateral sube 5 % por fase | No escala |
| Eliminación por la cámara | Cuando el cuerpo entero sale por abajo | Muere con unas 0,75 u todavía visibles (`PlayerKiller` en `CameraRig`) |
| Cajas de regalo | Punto al azar en todo el ancho, 2–3 por ronda de 40 s | A ±3 u de un jugador al azar y cada 5 s en `Main_Level` |
| Números del listón | Cámara +6 %; primer listón a 100 s, −15, mínimo 40 | Cámara +8 %; 65 s, −10, mínimo 15 (los puso Mateo el 16 sep; puede que el viejo sea el GDD) |
