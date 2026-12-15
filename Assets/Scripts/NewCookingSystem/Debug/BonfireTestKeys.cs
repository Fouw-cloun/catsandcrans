using System.Collections.Generic;
using FishNet;
using FishNet.Managing;
using FishNet.Object;
using UnityEngine;
#if UNITY_EDITOR
using UnityEngine.SceneManagement;
#endif
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace CatCooks.Food.Tools
{
    /// <summary>
    /// ВРЕМЕННЫЙ ТЕСТ КОСТРА И КАСТРЮЛИ. Только хост. Удалить, когда не нужен.
    ///
    ///   Ctrl+F10 — казан на огонь / обратно. U управляет крышкой
    ///   F9  — СКОВОРОДУ на огонь; ещё раз — на свободное место рядом с костром
    ///   F10 — кастрюлю на огонь (в точку Pot Dock костра); ещё раз — на свободное место рядом с костром
    ///   F11 — накидать доски
    ///   F12 — поджечь
    ///   F3  — раздуть (воздух)
    ///   U   — крышка посуды на огне
    ///   O   — ДУХОВКУ на огонь (в ту же точку костра); ещё раз — на свободное место рядом с костром
    ///   L   — крышка духовки: откинуть / закрыть
    ///   I   — люк на крышке духовки: открыть / закрыть
    ///   Всё сразу — клавиша All Key (по умолчанию нет) или галка Auto On Start.
    ///
    /// Вешается на любой объект сцены (удобно — на сам костёр). Доски кладутся
    /// как обычные, поджиг — BonfirePit.ServerDebugIgnite (без горелки).
    ///
    /// МЕСТО СПАВНА: при старте сервера запоминается, где стоят вся тара и духовки. Что стояло на огне,
    /// когда туда ставят другое, — уезжает на своё место (а не «вбок», где его снова хватал магнит).
    /// Повторное нажатие той же клавиши — вернуть на место. Точка огня отпускает тару (ReleaseForCrane),
    /// духовка снимается с огня (ServerUnseat), скорость обнуляется, кинематика — как была при старте.
    /// </summary>
    public sealed class BonfireTestKeys : MonoBehaviour
    {
        public const KeyCode DefaultKazanKey = KeyCode.F10;
        public static KeyCode EffectiveKazanKey(KeyCode configured) =>
            configured is KeyCode.Insert or KeyCode.RightBracket or KeyCode.F8 ? DefaultKazanKey : configured;

#if UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterLocalTestKeys()
        {
            SceneManager.sceneLoaded -= EnsureLocalTestKeys;
            SceneManager.sceneLoaded += EnsureLocalTestKeys;
        }

        private static void EnsureLocalTestKeys(Scene scene, LoadSceneMode mode)
        {
            if (!SteamLobby.IsEditorKitchenTest) return;
            foreach (BonfireTestKeys keys in FindObjectsByType<BonfireTestKeys>(FindObjectsSortMode.None))
                if (keys.isActiveAndEnabled && keys.gameObject.scene == scene) return;
            foreach (BonfirePit pit in FindObjectsByType<BonfirePit>(FindObjectsSortMode.None))
            {
                if (!pit.isActiveAndEnabled || pit.gameObject.scene != scene || pit.PotDock == null) continue;
                BonfireTestKeys keys = pit.gameObject.AddComponent<BonfireTestKeys>();
                keys._bonfire = pit;
                keys._dock = pit.PotDock;
                return;
            }
        }
#endif

        [Header("Что тестируем (пусто — найдётся само)")]
        [Tooltip("Костёр. Пусто — на этом объекте или ближайший к игроку.")]
        [SerializeField] private BonfirePit _bonfire;
        [Tooltip("Точка, куда ставится кастрюля. Пусто — Pot Dock костра.")]
        [SerializeField] private CookwareDock _dock;
        [Tooltip("Кастрюля. Пусто — ближайшая к игроку тара с Cookware Heat (не сковорода).")]
        [SerializeField] private Cookware _pot;
        [Tooltip("Сковорода. Пусто — ближайшая тара «Сковорода» (Def плоская или в названии pan/сковор).")]
        [SerializeField] private Cookware _pan;
        [Tooltip("Казан для плова. Пусто — ближайшая тара с Plov Pot.")]
        [SerializeField] private Cookware _kazan;

        [Header("Клавиши")]
        [Tooltip("Клавиша для постановки и снятия казана. Нажимается с Ctrl.")]
        [SerializeField] private KeyCode _kazanSetupKey = DefaultKazanKey;
        [Tooltip("Сковороду на огонь / обратно на место")]
        [SerializeField] private KeyCode _panKey = KeyCode.F9;
        [SerializeField] private KeyCode _potKey = KeyCode.F10;
        [SerializeField] private KeyCode _fillKey = KeyCode.F11;
        [SerializeField] private KeyCode _igniteKey = KeyCode.F12;
        [SerializeField] private KeyCode _airKey = KeyCode.F3;
        [Tooltip("Накрыть кастрюлю крышкой / снять крышку")]
        [SerializeField] private KeyCode _lidKey = KeyCode.U;
        [Tooltip("Префаб крышки — если свободной крышки в сцене нет, создастся из него")]
        [SerializeField] private GameObject _lidPrefab;
        [Header("Духовка")]
        [SerializeField] private KeyCode _ovenKey = KeyCode.O;
        [SerializeField] private KeyCode _ovenLidKey = KeyCode.L;
        [SerializeField] private KeyCode _ovenHatchKey = KeyCode.I;
        [Header("Хлеб (котлеты)")]
        [Tooltip("Готовый хлеб перед камерой — чтобы не печь каждый тест. Shift — следующий вид (буханка / багет)")]
        [SerializeField] private KeyCode _breadKey = KeyCode.Alpha6;
        [Tooltip("Префабы хлеба. Пусто — берутся из форм для хлеба (Bread Mold) в сцене")]
        [SerializeField] private GameObject[] _breadPrefabs;
        [Tooltip("Всё сразу: кастрюля + доски + поджог")]
        [SerializeField] private KeyCode _allKey = KeyCode.None;

        [Header("Сколько")]
        [Range(1, 60)][SerializeField] private int _planks = 6;
        [Range(0.05f, 1f)][SerializeField] private float _air = 0.6f;

        [Header("Авто")]
        [Tooltip("Через пару секунд после старта сам ставит кастрюлю, кладёт доски и поджигает")]
        [SerializeField] private bool _autoOnStart;
        [SerializeField] private float _autoDelay = 3f;

        [Header("Экран")]
        [SerializeField] private bool _hud = true;

        private float _autoAt;
        private bool _autoDone;
        private string _last = "";
        private float _kazanStatusUntil;
        private static int _lastKazanKeyFrame = -1;
        private static bool TestServerStarted => NetworkManager.Instances.Count > 0 && InstanceFinder.IsServerStarted;
        // Старые сцены и экземпляры префабов могут хранить прежнее значение.
        private KeyCode KazanKey => EffectiveKazanKey(_kazanSetupKey);

        private void Start() => _autoAt = Time.time + _autoDelay;

        private void Update()
        {
            bool kazanPressed = Down(KazanKey);
            bool toggleKazan = kazanPressed && (ReadKey(KeyCode.LeftControl, false) || ReadKey(KeyCode.RightControl, false));
            if (toggleKazan) _kazanStatusUntil = Time.unscaledTime + 4f;
            if (!TestServerStarted)
            {
                _homesTaken = false;
                if (toggleKazan || Down(_panKey) || Down(_potKey) || Down(_fillKey) ||
                    Down(_igniteKey) || Down(_airKey) || Down(_lidKey) || Down(_allKey) ||
                    Down(_ovenKey) || Down(_ovenLidKey) || Down(_ovenHatchKey) || Down(_breadKey))
                    ReportNoServer();
                return;
            }
            if (!_homesTaken) TakeHomes();

            if (_autoOnStart && !_autoDone && Time.time >= _autoAt) { _autoDone = true; All(); }

            if (toggleKazan && _lastKazanKeyFrame != Time.frameCount)
            {
                _lastKazanKeyFrame = Time.frameCount;
                ToggleKazan();
            }
            bool TestKey(KeyCode key) => (!toggleKazan || key != KazanKey) && Down(key);
            if (TestKey(_panKey)) PanToFire();
            if (TestKey(_potKey)) PotToFire();
            if (TestKey(_fillKey)) Fill();
            if (TestKey(_igniteKey)) Ignite();
            if (TestKey(_airKey)) Blow();
            if (TestKey(_allKey)) All();
            if (TestKey(_lidKey)) ToggleLid(CookwareOnFire() ?? Pot());
            if (TestKey(_ovenKey)) OvenToFire();
            if (TestKey(_ovenLidKey)) ToggleOvenLid();
            if (TestKey(_ovenHatchKey)) ToggleHatch();
            if (TestKey(_breadKey)) SpawnBread(ReadKey(KeyCode.LeftShift, false) || ReadKey(KeyCode.RightShift, false));
        }

        private void ReportNoServer() => Say(NetworkManager.Instances.Count > 0 && InstanceFinder.IsClientStarted
            ? "этот экземпляр игры — клиент. Отладочные команды выполняет хост"
            : "FishNet-сервер не запущен. Для локальной проверки открой «Плов → Запустить тест кухни без Steam»");

        public string TestToggleKazan()
        {
            if (!TestServerStarted) { ReportNoServer(); return _last; }
            if (!_homesTaken) TakeHomes();
            ToggleKazan();
            return _last;
        }

        // ───────────────────────── хлеб по кнопке ─────────────────────────

        private int _breadIdx;

        private List<GameObject> BreadPrefabs()
        {
            var list = new List<GameObject>();
            if (_breadPrefabs != null) foreach (GameObject g in _breadPrefabs) if (g != null && !list.Contains(g)) list.Add(g);
            if (list.Count > 0) return list;
            var f = typeof(BreadMold).GetField("_breadPrefab", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (f != null)
                foreach (BreadMold m in Object.FindObjectsByType<BreadMold>(FindObjectsSortMode.None))
                {
                    GameObject g = f.GetValue(m) as GameObject;
                    if (g != null && !list.Contains(g)) list.Add(g);
                }
            return list;
        }

        /// <summary>Готовый (испечённый) хлеб перед камерой. Shift — следующий вид.</summary>
        private void SpawnBread(bool next)
        {
            List<GameObject> list = BreadPrefabs();
            if (list.Count == 0) { Say("хлеба нет: в сцене нет форм для хлеба (Bread Mold) и пусто Bread Prefabs у Bonfire Test Keys"); return; }
            if (next) _breadIdx++;
            GameObject prefab = list[((_breadIdx % list.Count) + list.Count) % list.Count];
            Camera cam = Camera.main;
            Vector3 fwd = cam != null ? cam.transform.forward : Vector3.forward;
            Vector3 at = (cam != null ? cam.transform.position : Vector3.zero) + fwd * 1.5f + Vector3.up * 0.2f;
            GameObject go = Instantiate(prefab, at, Quaternion.LookRotation(Vector3.ProjectOnPlane(fwd, Vector3.up).normalized + Vector3.forward * 1e-4f, Vector3.up));
            FoodPiece fp = go.GetComponent<FoodPiece>();
            if (fp != null) fp.ServerPreset(null, FoodState.Baked, 100, 100, 100);
            InstanceFinder.ServerManager.Spawn(go);
            Say($"хлеб «{prefab.name}» — испечённый (Shift+{_breadKey} — другой вид)");
        }

        private static bool Down(KeyCode key) => ReadKey(key, true);

        private static bool ReadKey(KeyCode key, bool pressed)
        {
            if (key == KeyCode.None) return false;
#if ENABLE_LEGACY_INPUT_MANAGER
            if (pressed ? Input.GetKeyDown(key) : Input.GetKey(key)) return true;
#endif
#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null) return false;
            if (!System.Enum.TryParse(InputSystemKeyName(key), out Key inputKey)) return false;
            var control = keyboard[inputKey];
            return pressed ? control.wasPressedThisFrame : control.isPressed;
#else
            return false;
#endif
        }

#if ENABLE_INPUT_SYSTEM
        private static string InputSystemKeyName(KeyCode key)
        {
            if ((int)key >= (int)KeyCode.Alpha0 && (int)key <= (int)KeyCode.Alpha9)
                return "Digit" + ((int)key - (int)KeyCode.Alpha0);
            return key switch
            {
                KeyCode.Return => "Enter",
                KeyCode.LeftControl => "LeftCtrl",
                KeyCode.RightControl => "RightCtrl",
                _ => key.ToString().Replace("Keypad", "Numpad")
            };
        }
#endif

        private void All() { PotToFire(); Fill(); Ignite(); }

        // ───────────────────────── поиск ─────────────────────────

        private static Vector3 Me => Camera.main != null ? Camera.main.transform.position : Vector3.zero;

        private BonfirePit Pit()
        {
            if (_bonfire != null && _bonfire.isActiveAndEnabled) return _bonfire;
            BonfirePit own = GetComponentInParent<BonfirePit>();
            if (own != null && own.isActiveAndEnabled) return own;
            BonfirePit best = null; float bd = float.MaxValue;
            foreach (BonfirePit p in BonfirePit.All)
            {
                if (p == null || !p.isActiveAndEnabled) continue;
                float d = (p.transform.position - Me).sqrMagnitude;
                if (d < bd) { bd = d; best = p; }
            }
            return best;
        }

        private CookwareDock Dock(BonfirePit pit)
        {
            if (pit != null)
            {
                CookwareDock d = pit.PotDock;
                if (d != null && d.isActiveAndEnabled) return d;
                if (_dock != null && _dock.isActiveAndEnabled && _dock.transform.IsChildOf(pit.transform)) return _dock;
                foreach (CookwareDock candidate in pit.GetComponentsInChildren<CookwareDock>())
                    if (candidate.isActiveAndEnabled) return candidate;
                return null;
            }
            return _dock != null && _dock.isActiveAndEnabled && _dock.gameObject.scene == gameObject.scene ? _dock : null;
        }

        private Cookware Pot()
        {
            if (_pot != null) return _pot;
            Cookware best = null; float bd = float.MaxValue;
            foreach (Cookware c in Cookware.All)
            {
                if (c == null || c.GetComponent<CookwareHeat>() == null || c.GetComponent<BakeOven>() != null || IsPan(c)) continue;
                if (c.GetComponent<MixerDough>() != null || c.GetComponent<PlovPot>() != null || BakeOven.Holds(c)) continue;
                float d = (c.transform.position - Me).sqrMagnitude;
                if (d < bd) { bd = d; best = c; }
            }
            return best;
        }

        private Cookware Pan()
        {
            if (_pan != null) return _pan;
            Cookware best = null; float bd = float.MaxValue;
            foreach (Cookware c in Cookware.All)
            {
                if (c == null || !IsPan(c) || BakeOven.Holds(c)) continue;
                float d = (c.transform.position - Me).sqrMagnitude;
                if (d < bd) { bd = d; best = c; }
            }
            return best;
        }

        private Cookware Kazan()
        {
            if (_kazan != null && _kazan.isActiveAndEnabled && _kazan.TryGetComponent<PlovPot>(out _) &&
                _kazan.gameObject.scene == gameObject.scene) return _kazan;
            CookwareDock dock = Dock(Pit());
            Cookware best = null;
            float nearest = float.PositiveInfinity;
            Vector3 viewer = Me;
            foreach (Cookware c in Cookware.All)
            {
                if (c == null || !c.IsServerInitialized || c.gameObject.scene != gameObject.scene ||
                    !c.TryGetComponent<PlovPot>(out _) || BakeOven.Holds(c)) continue;
                if (OnFire(c, dock)) return c;
                float distance = (c.transform.position - viewer).sqrMagnitude;
                if (distance >= nearest) continue;
                nearest = distance;
                best = c;
            }
            return best;
        }

        private Cookware CookwareOnFire()
        {
            CookwareDock dock = Dock(Pit());
            if (dock == null) return null;
            foreach (Cookware c in Cookware.All)
                if (OnFire(c, dock)) return c;
            return dock.Current;
        }

        /// <summary>Сковорода: Def плоская (Flat) или «Сковорода», или в имени объекта pan / skovorod / сковор.</summary>
        public static bool IsPan(Cookware c)
        {
            if (c == null) return false;
            if (c.Def != null)
            {
                if (c.Def.Kind == CookwareKind.Flat) return true;
                if (!string.IsNullOrEmpty(c.Def.Title) && c.Def.Title.ToLowerInvariant().Contains("сковор")) return true;
            }
            string n = c.name.ToLowerInvariant();
            return n.Contains("pan") || n.Contains("skovorod") || n.Contains("сковор");
        }

        // ───────────────────────── место спавна ─────────────────────────

        private struct Home { public Vector3 Pos; public Quaternion Rot; public bool Kin; }
        private readonly Dictionary<Transform, Home> _home = new Dictionary<Transform, Home>();
        private bool _homesTaken;

        private void TakeHomes()
        {
            _homesTaken = true;
            _home.Clear();
            foreach (Cookware c in Cookware.All) if (c != null) Remember(c.transform);
            foreach (BakeOven o in BakeOven.All) if (o != null) Remember(o.transform);
            Debug.Log($"[Тест костра] запомнил места спавна: {_home.Count} шт. (тара и духовки) — повторная клавиша вернёт туда", this);
        }

        private void Remember(Transform t)
        {
            if (t == null || _home.ContainsKey(t)) return;
            Rigidbody rb = t.GetComponent<Rigidbody>();
            _home[t] = new Home { Pos = t.position, Rot = t.rotation, Kin = rb != null && rb.isKinematic };
        }

        /// <summary>Стоит ли тара в точке огня (поставлена, едет магнитом или просто подключена).</summary>
        private static bool OnFire(Cookware c, CookwareDock dock)
        {
            if (c == null || dock == null) return false;
            if (c.TryGetComponent(out PlovPot kazan)) return kazan.IsSeatedAt(dock);
            Rigidbody rb = c.GetComponent<Rigidbody>();
            return rb != null ? dock.HasCraneClaim(rb) : dock.Current == c;
        }

        private static bool HeldByPlayer(Cookware c)
        {
            var item = c.GetComponent<InteractableItem>();
            return item != null && (item.ServerHolder != null || item.IsHeldNet);
        }

        /// <summary>Вернуть на место спавна: отпустить из точек огня, снять духовку с огня, поставить как было при старте.</summary>
        private bool GoHome(Transform t)
        {
            if (t == null) return false;
            if (!_home.TryGetValue(t, out Home h))
            {
                Say($"«{t.name}»: место спавна не запомнено (появилась после старта) — убираю вбок");
                return false;
            }
            NetworkObject nob = t.GetComponent<NetworkObject>();
            if (nob != null && nob.Owner.IsValid) nob.RemoveOwnership();
            Rigidbody rb = t.GetComponent<Rigidbody>();
            if (rb != null)
                foreach (CookwareDock d in FindObjectsByType<CookwareDock>(FindObjectsSortMode.None))
                    if (d != null && d.HasCraneClaim(rb)) d.ReleaseForCrane(rb);       // точка отпускает и пару секунд не хватает снова
            BakeOven oven = t.GetComponent<BakeOven>();
            if (oven != null && oven.IsSeated) oven.ServerUnseat();
            if (rb != null)
            {
                if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
                rb.isKinematic = true;
                rb.position = h.Pos; rb.rotation = h.Rot;
            }
            t.SetPositionAndRotation(h.Pos, h.Rot);
            if (rb != null)
            {
                rb.isKinematic = h.Kin;
                if (!h.Kin) { rb.useGravity = true; rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; rb.WakeUp(); }
            }
            Physics.SyncTransforms();
            Say($"«{t.name}» → на место спавна");
            return true;
        }

        // F10 moves a single assembly. Loose lids are obstacles, never cargo.
        sealed class SoupMove
        {
            readonly Cookware pot;
            readonly Vector3 origin;
            readonly Quaternion inverse;
            readonly Dictionary<Rigidbody,(Vector3 offset,Quaternion rotation)> cargo=new();

            public SoupMove(Cookware c)
            {
                pot=c;
                origin=c.transform.position;
                inverse=Quaternion.Inverse(c.transform.rotation);
                void Save(Rigidbody rb)
                {
                    if(rb && rb.transform!=c.transform)
                        cargo[rb]=(inverse*(rb.position-origin),inverse*rb.rotation);
                }
                var soup=c.GetComponent<CookwareSoupFloat>();
                void Add(FoodPiece piece)
                {
                    if(piece && !piece.IsHeld && !piece.IsConsumed && (!soup || soup.Inside(piece)))
                        Save(piece.GetComponent<Rigidbody>());
                }
                foreach(var piece in c.Loose)Add(piece);
                if(soup && c.InsideVolume)
                {
                    Bounds b=c.InsideVolume.bounds;
                    foreach(var col in Physics.OverlapBox(b.center,b.extents))
                        Add(col.GetComponentInParent<FoodPiece>());
                }
                if(c.TryGetComponent(out PotLidSocket socket) && socket.HasLid)
                    Save(socket.Lid.GetComponent<Rigidbody>());
            }
            public void Restore()
            {
                var t=pot.transform;
                foreach(var pair in cargo)
                {
                    var rb=pair.Key;
                    if(!rb)continue;
                    if(!rb.isKinematic){rb.linearVelocity=Vector3.zero;rb.angularVelocity=Vector3.zero;}
                    rb.position=t.position+t.rotation*pair.Value.offset;
                    rb.rotation=t.rotation*pair.Value.rotation;
                    rb.transform.SetPositionAndRotation(rb.position,rb.rotation);
                }
                Physics.SyncTransforms();
            }
            public bool Park(Vector3 seat,float clearance)
            {
                if(!pot.TryGetComponent(out Rigidbody rb))return false;
                // Dock already holds the pot upright. Measure the actual base, not its pivot.
                Bounds bounds=default;
                bool found=false;
                foreach(var col in pot.GetComponentsInChildren<Collider>())
                {
                    if(!col.enabled || col.isTrigger || col.attachedRigidbody!=rb)continue;
                    if(found)bounds.Encapsulate(col.bounds);else bounds=col.bounds;
                    found=true;
                }
                if(!found)return false;
                float r=Mathf.Max(bounds.extents.x,bounds.extents.z);
                float support=r*.72f;
                if(pot.InsideVolume)
                {
                    var e=pot.InsideVolume.bounds.extents;
                    support=Mathf.Min(support,Mathf.Min(e.x,e.z)*.9f);
                }
                float start=Mathf.Max(clearance,r*2+.32f,2.1f);
                bool Own(Collider col)=>col.attachedRigidbody==rb ||
                    (col.attachedRigidbody && cargo.ContainsKey(col.attachedRigidbody));
                for(int ring=0;ring<4;ring++)
                for(int step=0;step<16;step++)
                {
                    var center=seat+Quaternion.Euler(0,22.5f*step,0)*Vector3.right*(start+.45f*ring);
                    float high=float.NegativeInfinity,low=float.PositiveInfinity;
                    bool ok=true;
                    for(int j=0;j<=8;j++)
                    {
                        var probe=center+(j==0?Vector3.zero:Quaternion.Euler(0,j*45,0)*Vector3.right*support);
                        if(!Physics.Raycast(probe+Vector3.up*.45f,Vector3.down,out var hit,3.5f,~0,QueryTriggerInteraction.Ignore)
                            || hit.rigidbody || hit.normal.y<.995f || hit.collider.gameObject.scene!=pot.gameObject.scene
                            || hit.collider.GetComponentInParent<PotLidItem>()){ok=false;break;}
                        high=Mathf.Max(high,hit.point.y);
                        low=Mathf.Min(low,hit.point.y);
                        if(high-low>.025f){ok=false;break;}
                    }
                    if(!ok)continue;
                    var half=bounds.extents+new Vector3(.1f,.2f,.1f);
                    center.y=high+.012f+half.y;
                    foreach(var col in Physics.OverlapBox(center,half,Quaternion.identity,~0,QueryTriggerInteraction.Ignore))
                        if(!Own(col)){ok=false;break;}
                    if(!ok)continue;
                    center.y=high+.016f+bounds.extents.y;
                    var to=origin+center-bounds.center;
                    var rot=pot.transform.rotation;
                    foreach(var dock in FindObjectsByType<CookwareDock>(FindObjectsSortMode.None))
                        if(dock && dock.HasCraneClaim(rb))dock.ReleaseForCrane(rb);
                    rb.position=to;rb.rotation=rot;
                    pot.transform.SetPositionAndRotation(to,rot);
                    rb.isKinematic=false;rb.useGravity=true;
                    rb.linearVelocity=Vector3.zero;rb.angularVelocity=Vector3.zero;
                    Restore();
                    return true;
                }
                return false;
            }
        }

        /// <summary>Убрать с огня: на место спавна, а если его нет — вбок.</summary>
        private bool Clear(Cookware c, Vector3 seat, int i, float clearance = 0f)
        {
            if (c == null) return true;
            if (c.TryGetComponent(out PlovPot kazan) && kazan.FindSeatedDock() != null)
            {
                bool removed = kazan.TryRemoveFromFire(out string message, clearance + i * .8f);
                Say(message);
                return removed;
            }
            if(c.GetComponent<CookwareSoupFloat>() || c==Pot())
            {
                Physics.SyncTransforms();
                bool parked=new SoupMove(c).Park(seat,clearance);
                Say(parked?"Кастрюля рядом с костром":"Нет ровного свободного места рядом. Кастрюля осталась на огне");
                return parked;
            }
            PhysicsStability.MeasureItem(c, out _, out float radius, out _);
            float distance = Mathf.Max(2.5f, clearance, radius * 2.15f);
            if (_home.TryGetValue(c.transform, out Home home) &&
                Vector3.ProjectOnPlane(home.Pos - seat, Vector3.up).sqrMagnitude >= distance * distance &&
                GoHome(c.transform)) return true;
            Vector3 side = Vector3.ProjectOnPlane(Camera.main != null ? Camera.main.transform.right : Vector3.right, Vector3.up).normalized;
            if (side.sqrMagnitude < 0.01f) side = Vector3.right;
            Vector3 to = CookwareDock.FindParkingSpot(c, seat, side, distance + i * 0.8f);
            Rigidbody orb = c.GetComponent<Rigidbody>();
            if (orb != null)
            {
                foreach (CookwareDock d in FindObjectsByType<CookwareDock>(FindObjectsSortMode.None))
                    if (d != null && d.HasCraneClaim(orb)) d.ReleaseForCrane(orb);
                orb.isKinematic = false; orb.useGravity = true; orb.position = to; orb.linearVelocity = Vector3.zero; orb.angularVelocity = Vector3.zero;
            }
            c.transform.position = to;
            _home[c.transform] = new Home { Pos = to, Rot = c.transform.rotation, Kin = false };
            Physics.SyncTransforms();
            Say($"«{c.name}» убрана с огня вбок");
            return true;
        }

        // ───────────────────────── действия ─────────────────────────

        private BakeOven Oven()
        {
            BakeOven best = null; float bd = float.MaxValue;
            foreach (BakeOven o in BakeOven.All)
            {
                if (o == null) continue;
                float d = (o.transform.position - Me).sqrMagnitude;
                if (d < bd) { bd = d; best = o; }
            }
            return best;
        }

        private void PotToFire()
        {
            Cookware pot = Pot();
            if (pot == null) { Say("не найдена кастрюля с Cookware Heat"); return; }
            Toggle(pot, "кастрюля");
        }

        private void PanToFire()
        {
            Cookware pan = Pan();
            if (pan == null) { Say("не найдена сковорода — выдели её и нажми CatCooks → Борщ → 1 (или впиши в поле Pan)"); return; }
            if (pan.GetComponent<CookwareHeat>() == null) Say($"⚠ у «{pan.name}» нет Cookware Heat — греться не будет (Борщ → 1)");
            Toggle(pan, "сковорода");
        }

        private void ToggleKazan()
        {
            Cookware kazan = Kazan();
            if (kazan == null) { Say("казан не найден — запусти «Плов → 2а. Настроить казан»"); return; }
            if (!kazan.IsServerInitialized)
            {
                Say("Казан найден, но FishNet его не зарегистрировал. Перенастрой казан в сцене и сохрани её.");
                return;
            }
            Toggle(kazan, "казан");
        }

        /// <summary>Поставить или снять с огня.</summary>
        private void Toggle(Cookware c, string what)
        {
            Remember(c.transform);
            CookwareDock dock = Dock(Pit());
            if (OnFire(c, dock))
            {
                if (HeldByPlayer(c)) { Say($"{what} у игрока в руках — положи её (G) и нажми ещё раз"); return; }
                Clear(c, dock.transform.position, 0, dock.MagnetRadius + .4f);
                return;
            }
            PlaceOnFire(c, dock);
        }

        private void OvenToFire()
        {
            BakeOven oven = Oven();
            if (oven == null) { Say("не найдена духовка (Bake Oven)"); return; }
            Remember(oven.transform);
            if (oven.IsSeated) { if (!GoHome(oven.transform)) { oven.ServerUnseat(); Say("духовка снята с огня (места спавна нет — стоит, где стояла)"); } return; }
            BonfirePit pit = Pit();
            if (pit == null) { Say("костёр не найден"); return; }
            // точка посадки: пустышка «OvenSeat» у костра (центр дна духовки, синяя ось — перед), иначе Pot Dock
            Transform seat = null;
            foreach (Transform t in pit.GetComponentsInChildren<Transform>(true)) if (t.name == "OvenSeat") { seat = t; break; }
            CookwareDock dock = Dock(pit);
            if (seat == null && dock != null) seat = dock.transform;
            if (seat == null) seat = pit.transform;
            // всё, что стоит на огне (кастрюля, сковорода), — на место спавна, иначе духовка встанет в них
            int moved = 0;
            var near = new List<Cookware>();
            foreach (Cookware c in Cookware.All)
            {
                if (c == null || c.transform.IsChildOf(oven.transform) || BakeOven.Holds(c) || c.GetComponent<BakeOven>() != null) continue;
                Vector3 d = c.transform.position - seat.position;
                if (new Vector2(d.x, d.z).magnitude > 1.5f || Mathf.Abs(d.y) > 2f) continue;
                near.Add(c);
            }
            foreach (Cookware c in near)
                if (!Clear(c, seat.position, moved++)) return;
            oven.ServerPlaceAt(seat);
            Say($"духовка → на огонь («{seat.name}»)");
        }

        /// <summary>Поставить тару в точку костра.</summary>
        private bool PlaceOnFire(Cookware pot, CookwareDock dock)
        {
            if (dock == null) { Say("нет точки Pot Dock у костра"); return false; }
            if (pot == null) { Say("тара не найдена"); return false; }

            if (HeldByPlayer(pot))
            {
                Say($"«{pot.name}» в руках — положи её (G) и нажми ещё раз");
                return false;
            }
            if (pot.TryGetComponent(out PlovPot kazan) &&
                !kazan.CanSeatBowl(pot.GetComponent<Rigidbody>(), out string bowlError))
            {
                Say(bowlError);
                return false;
            }

            // На огне стоит духовка — её на место спавна (иначе тара встанет в неё).
            BakeOven ov = Oven();
            if (ov != null && ov.IsSeated && BakeOven.SeatedAt(dock.transform.position))
                if (!GoHome(ov.transform)) { ov.ServerUnseat(); Say("духовка снята с огня"); }
            // В точке уже стоит другая тара (кастрюля, когда ставим сковороду) — на её место спавна.
            PhysicsStability.MeasureItem(pot, out _, out float incomingRadius, out _);
            float clearance = dock.MagnetRadius + incomingRadius + .4f;
            int parked = 0;
            foreach (Cookware c in Cookware.All)
            {
                if (c == null || c == pot || HeldByPlayer(c) || !OnFire(c, dock)) continue;
                if (!Clear(c, dock.transform.position, parked++, clearance)) return false;
            }
            // Точка сама ставит ровно: дном вниз, на подставку, центр дна — в точке, и фиксирует.
            if (pot.TryGetComponent(out Rigidbody body))
                foreach (CookwareDock previous in FindObjectsByType<CookwareDock>(FindObjectsSortMode.None))
                    if (previous != dock && previous.HasCraneClaim(body)) previous.ReleaseForCrane(body);
            var cargo=(pot.GetComponent<CookwareSoupFloat>() || pot==Pot())?new SoupMove(pot):null;
            if(cargo!=null)
            {
                dock.GetPlacementPose(pot,out var target,out _);
                var socket=pot.GetComponent<PotLidSocket>();
                foreach(var col in Physics.OverlapSphere(target,incomingRadius+.1f,~0,QueryTriggerInteraction.Ignore))
                {
                    var lid=col.GetComponentInParent<PotLidItem>();
                    if(lid && !(socket && socket.HasLid && socket.Lid.gameObject==lid.gameObject))
                    {Say("Убери свободную крышку с подставки");return false;}
                }
            }
            if (!dock.ServerPlace(pot, out string failure, reportPlacement: true)) { Say(failure); return false; }
            cargo?.Restore();
            if (pot.TryGetComponent<PlovPot>(out _)) _last = $"«{pot.name}» → {dock.name}. Проверка постановки в Console.";
            else Say($"«{pot.name}» → на огонь (стоит ровно)");
            return true;
        }

        private void Fill()
        {
            BonfirePit pit = Pit();
            if (pit == null) { Say("костёр не найден"); return; }
            var go = new GameObject("TestFuel (temp)");
            go.transform.position = pit.transform.position;
            BonfireFuel fuel = go.AddComponent<BonfireFuel>();
            fuel.ServerSetPlanks(_planks);
            pit.ServerAccept(fuel);
            if (go != null) Destroy(go);
            Say($"доски: {pit.Planks}");
        }

        private void Ignite()
        {
            BonfirePit pit = Pit();
            if (pit == null) { Say("костёр не найден"); return; }
            if (pit.IsBurning) { Say("уже горит"); return; }

            if (pit.Planks < 1) Fill();
            pit.ServerDebugIgnite();
            Say("костёр подожжён");
        }

        /// <summary>L: откидная крышка — открыть/закрыть; старая снимаемая — снять/надеть.</summary>
        private void ToggleOvenLid()
        {
            BakeOven oven = Oven();
            if (oven == null) { Say("не найдена духовка"); return; }
            if (oven.HingedLid != null)
            {
                oven.HingedLid.ServerToggle();
                Say(oven.HingedLid.IsOpen ? "духовка открыта (крышка откинута)" : "духовка закрыта");
                return;
            }
            Say("у духовки нет откидной крышки (Oven Hinged Lid)");
        }

        private void ToggleHatch()
        {
            BakeOven oven = Oven();
            if (oven == null) { Say("не найдена духовка"); return; }
            if (oven.HingedLid != null)
            {
                OvenVentHatch vh = oven.GetComponentInChildren<OvenVentHatch>(true);
                if (vh == null) { Say("у духовки нет люка (Oven Vent Hatch)"); return; }
                vh.ServerToggle();
                Say(vh.IsOpen ? "люк духовки открыт" : "люк духовки закрыт");
                return;
            }
            OvenVentHatch h = oven.Vent;
            if (h == null) { Say("у духовки нет люка (Oven Vent Hatch)"); return; }
            h.ServerToggle();
            Say(h.IsOpen ? "люк духовки открыт" : "люк духовки закрыт");
        }

        private void ToggleLid(Cookware pot)
        {
            PotLidSocket sock = pot != null ? pot.GetComponent<PotLidSocket>() : null;
            if (sock == null) { Say(pot == null ? "тара не найдена" : $"у «{pot.name}» нет Pot Lid Socket"); return; }

            if (sock.HasLid)
            {
                PotLidItem off = sock.ServerDetach();
                if (off != null)
                {
                    // Положить рядом, а не на кастрюлю — чтобы не мешала.
                    Vector3 side = Vector3.ProjectOnPlane(Camera.main != null ? Camera.main.transform.right : Vector3.right, Vector3.up).normalized;
                    if (side.sqrMagnitude < .01f) side = Vector3.right;
                    Vector3 at = pot.transform.position + side * 0.9f + Vector3.up * 0.3f;
                    if (pot.GetComponent<PlovPot>() != null && pot.TryGetComponent(out CookwareCavity cavity))
                        at = sock.Socket.position + side * (cavity.HalfAt(1f).x * 2.2f + .2f);
                    off.transform.position = at;
                    Rigidbody lrb = off.GetComponent<Rigidbody>();
                    if (lrb != null)
                    {
                        lrb.position = at;
                        if (!lrb.isKinematic) { lrb.linearVelocity = Vector3.zero; lrb.angularVelocity = Vector3.zero; }
                    }
                    if (off.TryGetComponent(out ItemBodyGuard guard)) guard.ServerRememberReleasePose();
                }
                Say("крышка снята");
                return;
            }

            CloseLid(pot, sock, assignedOnly: pot.GetComponent<PlovPot>() != null);
        }

        private void CloseLid(Cookware pot, PotLidSocket sock, bool assignedOnly)
        {
            // Своя крышка кастрюли (Pot Lid Socket → Assigned Lid) — её в первую очередь.
            PotLidItem best = sock.AssignedLid;
            if (assignedOnly && (best == null || best.NetworkObject == null || !best.NetworkObject.IsSpawned))
            {
                Say("казан на костре, его крышка не назначена или ещё не появилась в сети");
                return;
            }
            if (best != null && (best.IsAttached || (best.NetworkObject != null && best.NetworkObject.Owner.IsValid)))
            {
                Say($"своя крышка «{best.name}» сейчас {(best.IsAttached ? "на другой кастрюле" : "в руках")}");
                return;
            }
            if (best == null) best = FindFreeLid(pot);
            if (best == null && _lidPrefab != null)
            {
                GameObject go = Instantiate(_lidPrefab, sock.Socket.position, sock.Socket.rotation);
                Rigidbody rb = go.GetComponent<Rigidbody>();
                if (rb != null) rb.isKinematic = true;
                InstanceFinder.ServerManager.Spawn(go);
                best = go.GetComponent<PotLidItem>();
            }
            if (best == null) { Say("нет свободной крышки — назначь крышку в Pot Lid Socket → Assigned Lid (или Lid Prefab у Bonfire Test Keys)"); return; }
            AttachLid(sock, best);
        }

        private PotLidItem FindFreeLid(Cookware pot)
        {
            PotLidItem best = null; float bd = 9f * 9f;
            foreach (PotLidItem l in FindObjectsByType<PotLidItem>(FindObjectsSortMode.None))
            {
                if (l == null || l.IsAttached) continue;
                if (l.NetworkObject == null || !l.NetworkObject.IsSpawned) continue;      // не в сети — не годится
                if (l.NetworkObject.Owner.IsValid) continue;                             // в чьих-то руках
                float d = (l.transform.position - pot.transform.position).sqrMagnitude;
                if (d < bd) { bd = d; best = l; }
            }
            if (best == null && _lidPrefab == null)
                foreach (PotLidItem l in FindObjectsByType<PotLidItem>(FindObjectsSortMode.None))
                    if (l != null && !l.IsAttached && l.NetworkObject != null && l.NetworkObject.IsSpawned && !l.NetworkObject.Owner.IsValid) { best = l; break; }
            return best;
        }

        private void AttachLid(PotLidSocket sock, PotLidItem best)
        {
            bool ok = sock.ServerAttach(best);
            if (ok)
            {
                sock.GetLidPose(best, out Vector3 lp, out Quaternion lr);
                best.transform.SetPositionAndRotation(lp, lr);
                Bounds b = default(Bounds); bool any = false;
                foreach (Renderer r in best.GetComponentsInChildren<Renderer>())
                { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
                Say($"«{sock.name}» под крышкой «{best.name}» · точка {lp:F2} · размер крышки {(any ? b.size.ToString("F2") : "НЕТ МЕША")}");
            }
            else Say("не получилось накрыть");
        }

        private void Blow()
        {
            BonfirePit pit = Pit();
            if (pit == null) { Say("костёр не найден"); return; }
            if (!pit.IsBurning) { Say("сначала поджечь"); return; }
            pit.ServerAddAir(_air, Vector3.up);
            Say("раздули");
        }

        private void Say(string s)
        {
            _last = s;
            Debug.Log("[Тест костра] " + s, this);
        }

        // ───────────────────────── экран ─────────────────────────

        private GUIStyle _style;

        /// <summary>Сколько пикселей снизу занимает панель теста (аналитик тары рисуется над ней, а не поверх).</summary>
        public static float ReservedBottom { get; private set; }
        public static int ReservedFrame { get; private set; } = -10;

        private void OnGUI()
        {
            if (Time.unscaledTime < _kazanStatusUntil && !string.IsNullOrEmpty(_last))
            {
                float width = Mathf.Min(620f, Screen.width - 20f);
                GUI.Box(new Rect(10f, Screen.height * .72f, width, 30f), _last);
            }
            // F4 прячет и аналитик, и эту панель — одна кнопка на весь отладочный экран кухни
            if (!_hud || !CookwareAnalyzerHud.Visible || !CookwareAnalyzerHud.TestPanel) return;   // v33: Shift+F4
            if (_style == null)
                _style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 13, wordWrap = true };

            string text;
            if (!TestServerStarted) text = string.IsNullOrEmpty(_last) ? "Тест костра: только у хоста" : _last;
            else
            {
                BonfirePit pit = Pit();
                Cookware pot = Pot();
                CookwareHeat heat = pot != null ? pot.GetComponent<CookwareHeat>() : null;
                Cookware pan = Pan();
                CookwareHeat panHeat = pan != null ? pan.GetComponent<CookwareHeat>() : null;
                BakeOven oven = Oven();
                text = $"ТЕСТ КУХНИ (F4 скрыть) · тара под прицелом: J +ведро воды · Shift+J до полной · K опустошить\n" +
                       $"Костёр: {_fillKey} доски · {_igniteKey} поджечь · {_airKey} раздуть · {_lidKey} крышка\n" +
                       $"Казан: Ctrl+{KazanKey} поставить/снять · {_panKey} сковорода · {_potKey} кастрюля\n" +
                       $"Духовка: {_ovenKey} на огонь/на место · {_ovenLidKey} открыть/закрыть · {_ovenHatchKey} люк · Хлеб: {_breadKey} (Shift — другой)" +
                       (oven != null ? $"  — {oven.TemperatureC:0}°C, {(oven.DoorOpen ? "открыта" : oven.VentOpen ? "люк открыт" : "закрыта")}, печётся {oven.BakingCount}, давление {oven.Pressure01 * 100f:0}%\n" : "  — духовки нет\n") +
                       (pit != null
                           ? $"Костёр: {pit.FireState}, досок {pit.Planks}, сила {Mathf.RoundToInt(pit.Intensity01 * 100f)}%, огонь {pit.PotTemperatureC:0}°C\n"
                           : "Костёр не найден\n") +
                       (heat != null ? $"Кастрюля «{pot.name}»: {heat.TemperatureC:0}°C{(heat.ServerBoiling ? " — КИПИТ" : "")} · огонь под ней {heat.FireC:0}°C · жидкости {heat.LiquidPortions} порц.\n" : "") +
                       (panHeat != null ? $"Сковорода «{pan.name}»: {panHeat.TemperatureC:0}°C · огонь под ней {panHeat.FireC:0}°C · {(pan.Def != null ? pan.Def.HeatProcess.ToString() : "—")}\n" : "") +
                       _last;
            }
            float w = 620f;
            float h = _style.CalcHeight(new GUIContent(text), w) + 6f;
            GUI.Box(new Rect(10, Screen.height - h - 10f, w, h), text, _style);
            ReservedBottom = h + 14f;
            ReservedFrame = Time.frameCount;
        }
    }
}
