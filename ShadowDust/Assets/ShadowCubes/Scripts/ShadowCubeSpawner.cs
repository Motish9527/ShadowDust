using System.Collections.Generic;
using UnityEngine;

namespace ShadowDust.ShadowCubes
{
    /// <summary>
    /// 每隔幾秒從牆前上方掉一顆新的方塊，落點限制在手影碰得到的範圍（數值在 ShadowCubesSettings 的「掉方塊」）。
    /// 場上超過上限就移除最舊的；掉出房間的也移除。F 暫停／繼續，R 清掉掉下來的方塊。
    /// </summary>
    public class ShadowCubeSpawner : MonoBehaviour
    {
        public ShadowCubesSettings settings;
        [Tooltip("新方塊隨機用這些材質")]
        public Material[] materials;
        [Tooltip("執行中是否在掉方塊（F 切換）")]
        public bool spawning = true;

        public float spawnY => settings.spawnHeight;
        float interval => settings.spawnInterval;
        Vector2 xRange => settings.spawnXRange;
        Vector2 zRange => settings.spawnZRange;
        Vector2 sizeRange => settings.cubeSizeRange;
        int maxAlive => settings.maxCubes;
        float killY => settings.removeBelowY;

        public int AliveCount => _alive.Count;
        public int TotalSpawned { get; private set; }
        public Rigidbody FirstSpawned { get; private set; }

        readonly List<Rigidbody> _alive = new List<Rigidbody>();
        float _timer;
        Transform _root;

        void Awake()
        {
            foreach (var a in System.Environment.GetCommandLineArgs())
                if (a == "-shadow3dtest") spawning = false; // 自動測試要固定的場景，由測試自己打開
            _root = new GameObject("Falling Cubes").transform;
            if (!settings.spawnOnStart) spawning = false;
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.F)) spawning = !spawning;
            if (Input.GetKeyDown(KeyCode.R)) ClearSpawned();

            for (int i = _alive.Count - 1; i >= 0; i--)
                if (_alive[i] == null || _alive[i].position.y < killY)
                {
                    if (_alive[i] != null) Destroy(_alive[i].gameObject);
                    _alive.RemoveAt(i);
                }

            if (!spawning) return;
            _timer += Time.deltaTime;
            while (_timer >= interval)
            {
                _timer -= interval;
                Spawn();
            }
        }

        public Rigidbody Spawn()
        {
            float size = Random.Range(sizeRange.x, sizeRange.y);
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "Falling Cube";
            go.transform.SetParent(_root, false);
            go.transform.SetPositionAndRotation(
                new Vector3(Random.Range(xRange.x, xRange.y), spawnY, Random.Range(zRange.x, zRange.y)),
                Random.rotation);
            go.transform.localScale = Vector3.one * size;
            if (materials != null && materials.Length > 0)
                go.GetComponent<MeshRenderer>().sharedMaterial = materials[TotalSpawned % materials.Length];
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = size * size * size * 2f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            rb.maxDepenetrationVelocity = 4f;
            _alive.Add(rb);
            if (FirstSpawned == null) FirstSpawned = rb;
            TotalSpawned++;
            while (_alive.Count > maxAlive)
            {
                if (_alive[0] != null) Destroy(_alive[0].gameObject);
                _alive.RemoveAt(0);
            }
            return rb;
        }

        public void ClearSpawned()
        {
            foreach (var rb in _alive)
                if (rb != null) Destroy(rb.gameObject);
            _alive.Clear();
            _timer = 0f;
            FirstSpawned = null;
        }
    }
}
