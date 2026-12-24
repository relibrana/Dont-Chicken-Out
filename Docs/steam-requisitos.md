# Requisitos del sistema en Steam

Ficha para pegar en Steamworks y de dónde sale cada valor. Medido el 22 dic 2026 (v0.11.0 más la CPU, aún sin commitear). **Publicado en Steamworks el 22 dic 2026.**

**Dónde va:** Steamworks > app de DCO > Editar página de la tienda > *Información básica* > Requisitos del sistema (Windows). Guardar, revisar la vista previa y **Publicar**. Steam exige los mínimos; los recomendados son opcionales. Quien revisa la ficha compara el juego con lo que pone aquí.

## Para pegar

Marcar **"Requiere un procesador y un sistema operativo de 64 bits"** en los dos. Tarjeta de sonido, red y VR: vacíos (la demo no tiene online).

| Campo | Mínimo | Recomendado |
|---|---|---|
| OS | Windows 10 64-bit (version 21H1 or later) | Windows 10/11 64-bit |
| Processor | Intel Core i3-6100 / AMD Ryzen 3 1200 | Intel Core i5-8400 / AMD Ryzen 5 2600 |
| Memory | 4 GB RAM | 8 GB RAM |
| Graphics | Intel HD Graphics 530 / NVIDIA GeForce GTX 650 / AMD Radeon R7 250 | NVIDIA GeForce GTX 1050 / AMD Radeon RX 560 |
| DirectX | Version 11 | Version 11 |
| Storage | 1 GB available space | 1 GB available space |

**Notas adicionales** (solo en Mínimo):

- **Inglés:** Local multiplayer for 2–4 players on one PC. Up to 2 players can share a keyboard; everyone else needs a controller.
- **Español (Latinoamérica):** Multijugador local para 2 a 4 jugadores en una misma PC. Hasta 2 jugadores pueden compartir el teclado; los demás necesitan un control.
- **Español (España):** Multijugador local para 2 a 4 jugadores en un mismo PC. Hasta 2 jugadores pueden compartir el teclado; los demás necesitan un mando.

## De dónde sale cada valor

| Valor | Origen |
|---|---|
| Windows 10 21H1 | Mínimo oficial de Unity 6.3 para juegos de Windows. Con una versión anterior no hay garantía de que arranque |
| DirectX 11 | El proyecto usa D3D11 y D3D12 de respaldo (`ProjectSettings`); la build corrió en D3D11 |
| 4 GB de RAM | El juego ocupó como máximo 261 MB; el resto es para Windows y Steam |
| 1 GB de disco | La build pesa 550 MB; margen para parches |
| Procesador | Medido y escalado (abajo). Es lo que más pesa: IA, física y lógica |
| Gráfica | Medida y escalada (abajo). Usa unos 200 MB de memoria de vídeo |

### Medición

Build normal (no de desarrollo), partida real de 4 CPUs de nivel 5 con hasta 58 piezas, 1920×1080, calidad Ultra, la única que usa el juego. PC: Ryzen 5 3600, RTX 3070, 32 GB. **OBS, Opera y Discord estaban abiertos** (sistema al 72 % antes de jugar), así que es un caso exigente.

| Prueba (32 s) | FPS medio | 1 % peor | Hilo principal: media / p95 / p99 | GPU: media |
|---|---|---|---|---|
| Sin límite | 214 | 55 | 4,1 / 11,9 / 16,2 ms | no fiable |
| Límite 60 | 60 | 54 | 2,5 / 4,1 / 7,7 ms | 0,8 ms |
| Límite 60, solo 2 núcleos | 59 | 45 | 3,4 / 7,4 / 15,9 ms | 0,7 ms |

A 60 FPS cada frame tiene 16,7 ms.

### Del PC de prueba al mínimo (calculado, no probado)

- **Procesador:** en PassMark de un hilo, el Ryzen 5 3600 marca 2557, el i3-6100 2145 y el Ryzen 3 1200 1925: de 1,2 a 1,3 veces más lentos. El peor p95 pasa de 7,4 a unos 9–10 ms: 60 FPS con bajones sueltos.
- **Gráfica:** en PassMark G3D, la RTX 3070 marca 22055 y la Intel HD 530, 984: unas 22 veces menos. Con 0,8 ms salen unos 17 ms en el caso peor (la 3070 no iba a su velocidad máxima, así que el real debería ser menor): 1080p cerca de 60 FPS. Si a alguien le va justo, puede bajar la resolución en Ajustes.

## Pendiente

- [ ] **Probar en una PC vieja de verdad.** Los mínimos son una estimación. Lo ideal es una de 2015–2017 sin tarjeta gráfica dedicada: partida de 4 y mirar el panel de F3 (FPS y peor frame). Si no sostiene ~60, subir el mínimo.
- [ ] Repetir la medición sin nada abierto. Hubo tirones sueltos de 50 a 230 ms y con OBS en marcha no se puede saber si son del juego.
- [ ] Revisar estos valores cuando entren los mapas nuevos y antes del lanzamiento.

## Fuentes

- [Requisitos de Unity 6.3](https://docs.unity3d.com/6000.3/Documentation/Manual/system-requirements.html)
- [Proceso de revisión de Steam](https://partner.steamgames.com/doc/store/review_process)
- [Encuesta de hardware de Steam, nov 2026](https://store.steampowered.com/hwsurvey/): 4 GB o más de RAM casi todos (menos de 4 GB: 0,02 %), Windows 10/11 el 93,5 %, 1920×1080 la resolución más común (49,9 %)
- PassMark: [procesadores, un hilo](https://www.cpubenchmark.net/singleThread.html) y [gráficas](https://www.videocardbenchmark.net/gpu_list.php)
