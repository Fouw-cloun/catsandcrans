using UnityEngine;

namespace CatCooks.Food
{
    internal static class CutletPrepRow
    {
        private static readonly string[] Names = { "Говяжий фарш", "Свиной фарш", "Соль", "Чёрный перец",
            "Панировочные сухари", "Мякиш в молоке", "Хлебная масса", "Котлетный замес", "Молоко", "Подсолнечное масло" };

        internal static void Build(CCStyleStand stand, int start, Material metal, int rowIndex)
        {
            if (stand.transform.Find("Котлеты • подготовка") != null) return;
            var row = new GameObject("Котлеты • подготовка").transform;
            row.SetParent(stand.transform,false);
            float step = Mathf.Max(.40f,stand.PlateStep);
            row.localPosition = new Vector3(start*stand.PlateStep,0,
                stand.PlateRowZ-rowIndex*Mathf.Max(.80f,stand.PlateSize.y*2.6f));
            PattyAppearance.Stand(row,step,stand.Labels);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            CutletHeapGallery.Build(stand,row,metal);
#endif
            for (int i=0;i<Names.Length;i++)
            {
                PrepLook look = (PrepLook)(i+1);
                var slot = new GameObject(Names[i]).transform;
                slot.SetParent(row,false);
                slot.localPosition = Vector3.right*(i*step);
                bool liquid = CutletPrepArt.Liquid(look);
                if (liquid)
                {
                    Draw(slot,Resources.Load<Mesh>(CutletPrepArt.Folder+"Pail"),metal,Vector3.one);
                    Draw(slot,Resources.Load<Mesh>(CutletPrepArt.Folder+"SampleLiquid"),CutletPrepArt.Paint(look),Vector3.one,look);
                }
                else
                {
                    float r = Mathf.Min(.17f,step*.34f);
                    Draw(slot,CutletPrepArt.Shape(look),CutletPrepArt.Paint(look),new Vector3(r,.72f*r,.93f*r));
                }
                if (!stand.Labels) continue;
                var tag = new GameObject("Подпись").transform;
                tag.SetParent(slot,false);
                tag.localPosition = Vector3.up*(liquid ? .36f : .25f+.05f*(i%2));
                var text = tag.gameObject.AddComponent<TextMesh>();
                text.text = Names[i]; text.anchor = TextAnchor.MiddleCenter;
                text.fontSize = 48; text.characterSize = Mathf.Min(.009f,step*.016f);
                text.color = new Color(1,.95f,.81f);
                CCStyleStandBillboard.SetFont(text);
                tag.gameObject.AddComponent<CCStyleStandBillboard>();
            }
        }

        private static void Draw(Transform slot, Mesh mesh, Material mat, Vector3 scale, PrepLook sample = PrepLook.None)
        {
            if (mesh == null || mat == null) return;
            var obj = new GameObject(mesh.name);
            obj.transform.SetParent(slot,false);
            obj.transform.localScale = scale;
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            obj.AddComponent<MeshRenderer>().sharedMaterial = mat;
            if (CutletPrepArt.Liquid(sample)) obj.AddComponent<MorsWaterSample>().SetLiquid(sample);
        }
    }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    // Static snapshots of the same contexts as FoodHeap, ScoopItem and CookwareHeapVisual.
    public sealed partial class FoodHeapRenderer
    {
        internal Material PreviewCutletHeap(ProductDef product, FoodState state, int column, int seed, float fold)
        {
            _preview = false;
            _toolState = column == 1 || column == 2 ? 1 : 0;
            if (_toolState == 1)
                ConfigureAsToolBlade(column == 1 ? new Vector2(.175f,.135f) : new Vector2(.235f,.185f),.18f);
            if (column == 3)
            {
                _shape = Shape.Fill;
                _footprint = new Vector2(.215f,.164f);
                _maxHeight = .18f;
                _fillRect = true;
                _fillCapacity = 8;
            }
            FoodHeapLook.Apply(this,product,state);
            Show(column == 2 ? 6 : column == 3 ? 5 : 2,FoodColors.Of(product,state),seed);
            if (_toolState == 1 && CutletPrepArt.Owns(_sub))
            {
                var dims = ScoopSubstanceView.Dims(_sub,_footprint,(column == 1 ? 2f : 6f)*_portionVolume);
                var paint = CutletPrepArt.Fit(_sub,_mesh,dims);
                if (paint != null) _mr.sharedMaterial = paint;
            }
            if (fold >= 0) SetCutletFold(fold,.5f,.1f);
            return _mr != null ? _mr.sharedMaterial : null;
        }
    }

    internal static class CutletHeapGallery
    {
        private static readonly string[] Columns = { "Пол", "Мастерок", "Лопата", "Тара", "Бросок", "С мастерка" };
        private static readonly (string title, FoodState state, string label)[] Products =
        {
            ("Говяжий фарш",FoodState.Minced,"Говядина"),
            ("Свиной фарш",FoodState.Minced,"Свинина"),
            ("Лук репчатый",FoodState.Grated,"Лук тёртый"),
            ("Мякиш",FoodState.PileSwollen,"Мякиш в молоке"),
            ("Хлебная масса",FoodState.None,"Хлебная масса"),
            ("Соль",FoodState.Scooped,"Соль"),
            ("Перец чёрный",FoodState.Scooped,"Чёрный перец"),
            ("Фарш для котлет",FoodState.Minced,"Замес"),
            ("Фарш отбитый",FoodState.Pounded,"Отбитый"),
            ("Панировочные сухари",FoodState.Scooped,"Сухари"),
            ("Фарш плохой",FoodState.Minced,"Плохой замес"),
            ("Фарш плохой отбитый",FoodState.Pounded,"Плохой отбитый"),
            ("Мука пшеничная",FoodState.Scooped,"Мука"),
            ("Дрожжи",FoodState.Scooped,"Дрожжи"),
            ("Тесто дрожжевое",FoodState.None,"Тесто"),
            ("Картофель",FoodState.Puree,"Толчёный"),
            ("Сливочное масло",FoodState.None,"Масло"),
            ("Пюре с комочками",FoodState.None,"С комочками"),
            ("Пюре картофельное",FoodState.None,"Пюре"),
            ("Пюре плохое",FoodState.None,"Плохое пюре")
        };

        private static Transform Node(Transform parent,string title,Vector3 position)
        {
            var t = new GameObject(title).transform;
            t.SetParent(parent,false);
            t.localPosition = position;
            return t;
        }

        private static void Label(Transform parent,string title,float y)
        {
            var t = Node(parent,title,Vector3.up*y);
            var text = t.gameObject.AddComponent<TextMesh>();
            text.anchor = TextAnchor.MiddleCenter;
            text.text = title;
            text.fontSize = 48;
            text.characterSize = .0058f;
            text.color = new Color(1,.95f,.81f);
            CCStyleStandBillboard.SetFont(text);
            t.gameObject.AddComponent<CCStyleStandBillboard>();
        }

        private static GameObject Part(Transform parent, PrimitiveType type, Material material, Vector3 pos, Vector3 size)
        {
            var go = GameObject.CreatePrimitive(type);
            go.transform.SetParent(parent,false);
            go.transform.localPosition = pos;
            go.transform.localScale = size;
            var col = go.GetComponent<Collider>();
            col.enabled = false;
            Object.Destroy(col);
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        private static void Tray(Transform slot,Material metal,int col)
        {
            float x = col==1 ? .38f : .49f, z = col==1 ? .30f : .39f;
            Part(slot,PrimitiveType.Cube,metal,new Vector3(0,.006f,0),new Vector3(x,.012f,z));
            if (col != 3)
            {
                float len = col==1 ? .17f : .32f;
                Part(slot,PrimitiveType.Cube,metal,new Vector3(0,.026f,-(z+len)*.5f),new Vector3(.043f,.044f,len));
                return;
            }
            for (int sign=-1;sign<=1;sign+=2)
            {
                Part(slot,PrimitiveType.Cube,metal,new Vector3(sign*x*.5f,.053f,0),new Vector3(.012f,.106f,z));
                Part(slot,PrimitiveType.Cube,metal,new Vector3(0,.053f,sign*z*.5f),new Vector3(x,.106f,.012f));
            }
        }

        internal static void Build(CCStyleStand stand,Transform row,Material metal)
        {
            var db = FoodDatabase.Instance;
            if (db == null || Application.isBatchMode) return;
            var gallery = Node(row,"Котлеты • кучки и перенос",new Vector3(0,0,3.55f));
            for (int j=0;j<Products.Length;j++)
            {
                var item = Products[j];
                var def = CCStyleStandSlot.FindByTitle(db,item.title);
                var line = Node(gallery,item.label,new Vector3((j/10)*5.35f,0,(j%10)*.94f));
                if (def == null || def.Title != item.title)
                {
                    if (stand.Labels) Label(line,"Нет • "+item.label,.3f);
                    continue;
                }
                Material scoop = null;
                ScoopAnimator.Serving serving = null;
                for (int col=0;col<Columns.Length;col++)
                {
                    var slot = Node(line,Columns[col],Vector3.right*(.75f*col));
                    if (CCStyleStand.FloorY(slot.position,stand.transform,out float y) && Mathf.Abs(y-slot.position.y)<.45f)
                        slot.position += Vector3.up*(y-slot.position.y+.003f);
                    if (col>=1 && col<=3) Tray(slot,metal,col);
                    if (col==5)
                    {
                        var ball = Part(slot,PrimitiveType.Sphere,scoop ?? metal,Vector3.up*.29f,Vector3.one*.245f);
                        var filter = ball.GetComponent<MeshFilter>();
                        filter.sharedMesh = serving != null ? serving.Create(ball.GetComponent<MeshRenderer>()) :
                            ScoopAnimator.ClumpMesh(filter.sharedMesh,FoodColors.Of(def,item.state));
                        if (serving != null) ball.transform.localRotation = Quaternion.Euler(24,16,-18);
                        ball.AddComponent<PattySampleMesh>().Mesh = filter.sharedMesh;
                        ball.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    }
                    else
                    {
                        float lift = col==4 ? .23f : col==0 ? 0f : .012f;
                        var t = Node(slot,"Порция",Vector3.up*lift);
                        var heap = t.gameObject.AddComponent<FoodHeapRenderer>();
                        var mat = heap.PreviewCutletHeap(def,item.state,col,37*j+11,j==7?1f:-1f);
                        if (col==1)
                        {
                            scoop = mat;
                            serving = ScoopAnimator.Serving.Capture(t.GetComponentInChildren<MeshRenderer>());
                        }
                    }
                    if (stand.Labels) Label(slot,item.label+"\n"+Columns[col],col>=4?.54f:.34f);
                }
            }
            // Keep failure states separate from the normal preparation sequence.
            var faults = new[] {
                ("Фарш для котлет",FoodState.Frozen,"Заморожен"),
                ("Фарш для котлет",FoodState.Spoiled,"Испорчен"),
                ("Бурда",FoodState.None,"Бурда"),
                ("Панировочные сухари",FoodState.PileDry,"Сухая кучка"),
                ("Картофель",FoodState.Boiled,"Варёный")
            };
            for (int k=0;k<faults.Length;k++)
            {
                var (title,state,label) = faults[k];
                var def = CCStyleStandSlot.FindByTitle(db,title);
                if (def == null || def.Title != title) continue;
                var bowl = Node(gallery,label,new Vector3(5.35f+k*.75f,0,-.89f));
                Tray(bowl,metal,3);
                var heap = Node(bowl,"Проба",Vector3.up*.012f).gameObject.AddComponent<FoodHeapRenderer>();
                heap.PreviewCutletHeap(def,state,3,111,-1f);
                if (stand.Labels) Label(bowl,label,.32f);
            }
            var mix = CCStyleStandSlot.FindByTitle(db,CookRecipeBook.Cutlets.Mince);
            if (mix == null) return;
            for (int k=0;k<5;k++)
            {
                var bowl = Node(gallery,"Замес "+k,new Vector3(k*.75f,0,-.89f));
                Tray(bowl,metal,3);
                var heap = Node(bowl,"Смесь",Vector3.up*.012f).gameObject.AddComponent<FoodHeapRenderer>();
                heap.PreviewCutletHeap(mix,FoodState.Minced,3,111,k*.25f);
                if (stand.Labels) Label(bowl,"Замес "+(k*25)+"%",.32f);
            }
        }
    }
#endif

}