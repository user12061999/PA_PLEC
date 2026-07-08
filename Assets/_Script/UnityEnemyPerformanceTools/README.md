# Unity Enemy Performance Tools

Drop these scripts into `Assets/Scripts/EnemyOptimization/`.

## Setup

1. Create an empty GameObject in your scene, for example `EnemyCrowdSpawner`.
2. Add `EnemyCrowdSpawner`.
3. Drag your enemy prefab into `Enemy Prefab`.
4. Set `Enemy Count` to `100`.
5. Press Play, or use the component context menu `Spawn Crowd`.

The spawner automatically creates `EnemyCrowdPerformanceManager` if there is not one in the scene, and automatically adds `EnemyAnimationBudgetAgent` to spawned enemies.

Optional: add `WebGLFrameRateSetter` to any scene object if you want to cap the whole game to 30 FPS. This is useful for WebGL, but it is separate from enemy animation throttling.

## Recommended WebGL Settings

- `Full Animation Count`: 10-20.
- `Medium Animation Count`: 30-50.
- `Medium Animation FPS`: 15-24.
- `Low Animation FPS`: 6-10.
- Turn off root motion for crowded enemies if possible.
- Use optimized rigs and fewer bones.
- Use one material per enemy when possible.

## GPU Instancing / Batching

`EnemyGpuInstancedCrowdRenderer` is for low-priority crowd enemies. It draws many copies of one mesh/material with `Graphics.DrawMeshInstanced`, so it can reduce draw calls heavily.

Use it like this:

1. Create an empty GameObject.
2. Add `EnemyGpuInstancedCrowdRenderer`.
3. Drag your enemy prefab into `Visual Prefab`, or assign a simple `Mesh` and `Material`.
4. Set `Instance Count` to the number of background enemies.

Important: this is a fake/batched crowd renderer. It does not run the enemy Animator. If the source prefab has `SkinnedMeshRenderer`, the script bakes one pose and draws that pose many times. Use it for background/low-priority enemies, while keeping only important enemies as real Animator GameObjects.

## Notes

`EnemyAnimationBudgetAgent` manually updates Animator for medium/low quality enemies. This keeps enemies visible but reduces how often their animation is evaluated.

If an enemy has gameplay scripts that are expensive, assign them to `Scripts To Throttle` on the agent. The manager can then lower their logic update rate too.
