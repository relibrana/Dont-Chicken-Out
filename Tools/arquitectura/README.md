# Mapa de arquitectura

Página interactiva para revisar la arquitectura del código (`Assets/Scripts`): módulos y scripts, dependencias, flujos paso a paso y un panel de salud (ciclos, acoplamiento, Update vs FixedUpdate, singletons).

- **Artefacto:** https://claude.ai/artifact/2Hi7iYkFjmYw4AzBHeX4nZ (slug `0a6e60a3-4578-464e-8e87-bfff28e3dbbe`)
- `scan.mjs`: escanea el código y escribe `architecture.json`. Sin dependencias, Node 18+.
- `flows.json`: los flujos, **curados a mano** (paso = archivo + método + qué hace, y notas "A revisar"). El escaneo marca los pasos que ya no existen.
- `index.html`: la página; lee `architecture.json`.

## Actualizar antes de una revisión

```
node Tools/arquitectura/scan.mjs
```

Luego volver a publicar `index.html` y `architecture.json` en el mismo artefacto (pedírselo a Claude con el slug de arriba). Si el escaneo avisa de pasos de flujo rotos, corregir `flows.json` primero.

## Límites

Las dependencias salen de buscar nombres de tipos en el código, sin compilar: no ve referencias por reflexión, por `SendMessage` ni las que solo se cablean en el inspector (UnityEvents, campos de prefab).
