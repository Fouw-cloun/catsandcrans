using System.Collections.Generic;
using System.Text;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DS=CatCooks.Food.CatCooksDessertSetup;
using B=CatCooks.Food.ChashuArt.Builder;
namespace CatCooks.Food
{
    internal static partial class TonkotsuSetup
    {
        static void Beam(B b,int slot,Vector3 c,Vector3 size)
        {
            Vector3 x=Vector3.right*size.x*.5f,y=Vector3.up*size.y*.5f,z=Vector3.forward*size.z*.5f;
            void Face(Vector3 o,Vector3 u,Vector3 v)=>b.Quad(slot,o-u-v,o+u-v,o+u+v,o-u+v,Vector2.zero,Vector2.right,Vector2.one,Vector2.up);
            Face(c+x,y,z);Face(c-x,z,y);Face(c+y,z,x);Face(c-y,x,z);Face(c+z,x,y);Face(c-z,y,x);
        }
        static AudioClip StrikeSound()
        {
            const string path="Assets/CatCooks/Food/Chashu/PressHit.wav";
            if(!System.IO.File.Exists(path))
            {
                const int rate=22050,n=11025;
                using(var writer=new System.IO.BinaryWriter(System.IO.File.Create(path)))
                {
                    void Tag(string s)=>writer.Write(System.Text.Encoding.ASCII.GetBytes(s));
                    Tag("RIFF");writer.Write(36+n*2);Tag("WAVE");Tag("fmt ");writer.Write(16);
                    writer.Write((short)1);writer.Write((short)1);writer.Write(rate);writer.Write(rate*2);
                    writer.Write((short)2);writer.Write((short)16);Tag("data");writer.Write(n*2);
                    var noise=new System.Random(39);
                    for(int i=0;i<n;i++)
                    {
                        float t=i/(float)rate;
                        float f=.44f*Mathf.Exp(-26*t)*Mathf.Sin(660*t)+.24f*Mathf.Exp(-11*t)*Mathf.Sin(3860*t)
                            +.16f*Mathf.Exp(-15*t)*Mathf.Sin(8920*t)+.15f*(float)(noise.NextDouble()*2-1)*Mathf.Exp(-97*t);
                        writer.Write((short)(32000*f));
                    }
                }
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
            }
            return AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        }
        static void BuildPress(PastaProfile a,List<NetworkObject> spawn,StringBuilder log)
        {
            a.DirectPress=true;
            var steel=Tint("PressSteel","465867",.55f);
            var yellow=Tint("PressStripe","FFBA18");
            var red=Tint("PressRed","DC4022");
            var black=Tint("PressRubber","21252C");
            var gold=Tint("PressDie","C28339",.62f);
            var palette=new[]{steel,yellow,red,black,a.Metal,gold};
            ushort id=checked((ushort)(DS.MaxId()+1));
            a.Ribbon=DS.Ensure("Гнездо широкой лапши",a.Raw.Group,a.Gold.color,.24f,true,DS.ProductsDir(),ref id,log);
            var strips=new B(1);
            for(int i=0;i<6;i++)
            {
                Vector3 P(int j,float w)
                {
                    float t=j*.28f+i*1.1f,r=.12f+.023f*Mathf.Sin(2*t+i);
                    return new Vector3(Mathf.Cos(t)*r,i*.016f-.04f+.01f*Mathf.Sin(t*3)+w,Mathf.Sin(t)*r*.9f);
                }
                for(int j=0;j<46;j++)
                {
                    var p=P(j,-.014f);var q=P(j,.014f);var u=P(j+1,.014f);var v=P(j+1,-.014f);
                    strips.Quad(0,p,q,u,v,Vector2.zero,Vector2.up,Vector2.one,Vector2.right);
                    strips.Quad(0,v,u,q,p,Vector2.zero,Vector2.up,Vector2.one,Vector2.right);
                    strips.Tube(0,q,u,.004f,.004f,0,5);
                }
            }
            var wideMesh=strips.Save("FlatNoodles");
            var wide=Make("WideNoodleNest",go=>{
                SetMesh(go,wideMesh,a.Gold);
                var so=new SerializedObject(Part<FoodPiece>(go));
                so.FindProperty("_product").objectReferenceValue=a.Ribbon;
                so.FindProperty("_startState").intValue=(int)FoodState.Raw;
                so.FindProperty("_count").intValue=1;so.ApplyModifiedPropertiesWithoutUndo();
            });
            a.WideNest=wide.gameObject;spawn.Add(wide);
            var root=GameObject.Find("Ramen_Impact_Press");
            if(!root)
            {
                root=new GameObject("Ramen_Impact_Press");
                Undo.RegisterCreatedObjectUndo(root,"Пресс для лапши");
                var pump=GameObject.Find("Pasta_Pump").transform;
                var rotation=Quaternion.Euler(0,pump.eulerAngles.y,0);
                Vector3 proposed=pump.position+rotation*Vector3.right*3.4f;
                Physics.SyncTransforms();
                bool placed=false;
                foreach(float distance in new[]{3.4f,4.6f,6f})
                {
                    for(int i=0;i<8;i++)
                    {
                        Vector3 point=pump.position+Quaternion.Euler(0,i*45,0)*rotation*Vector3.right*distance;
                        if(!Physics.Raycast(point+Vector3.up*.65f,Vector3.down,out var hit,10f,~0,QueryTriggerInteraction.Ignore) ||
                            hit.rigidbody || hit.normal.y<.99f)continue;
                        point=hit.point;
                        if(Physics.CheckBox(point+Vector3.up*1.28f,new Vector3(1.78f,1.24f,1.42f),rotation,~0,QueryTriggerInteraction.Ignore))continue;
                        bool supported=true;
                        foreach(int side in new[]{-1,1})
                            if(!Physics.Raycast(point+Vector3.up*.09f+rotation*Vector3.right*(side*1.52f),Vector3.down,out var foot,.14f,~0,QueryTriggerInteraction.Ignore)
                                || foot.rigidbody || Mathf.Abs(foot.point.y-point.y)>.03f)supported=false;
                        if(!supported)continue;
                        proposed=point;placed=true;break;
                    }
                    if(placed)break;
                }
                root.transform.SetPositionAndRotation(proposed,rotation);
                if(!placed)Debug.LogWarning("Для пресса не найден ровный пол. Переставь Ramen_Impact_Press в Scene перед запуском.",root);
            }
            int layer=LayerMask.NameToLayer("Interactable");
            if(layer>=0)root.layer=layer;
            var rb=Part<Rigidbody>(root);rb.isKinematic=true;rb.useGravity=false;
            Part<NetworkObject>(root);
            var press=Part<PastaPress>(root);press.Profile=a;press.Clang=StrikeSound();
            Transform Node(string name,Vector3 at)
            {
                var t=Child(root,name).transform;
                t.localPosition=at;t.gameObject.layer=root.layer;return t;
            }
            BoxCollider Solid(Transform t,Vector3 at,Vector3 size)
            {
                var box=Part<BoxCollider>(t.gameObject);box.center=at;box.size=size;return box;
            }
            var stand=new B(6);
            for(int side=-1;side<=1;side+=2)
            {
                float x=side*1.52f;
                Beam(stand,0,new Vector3(x,.79f,0),new Vector3(.14f,1.58f,.26f));
                Beam(stand,1,new Vector3(x,.065f,0),new Vector3(.32f,.13f,1.32f));
                Solid(Node("Post"+side,new Vector3(x,.79f,0)),Vector3.zero,new Vector3(.16f,1.58f,.28f));
                for(int z=-1;z<=1;z+=2)
                {
                    var p=new Vector3(side*.53f,1.48f,z*.235f);
                    stand.Tube(4,p,p+Vector3.up*.83f,.038f,.038f);
                    stand.Tube(3,p+Vector3.up*.8f,p+Vector3.up*.86f,.066f,.066f,0,6);
                    stand.Tube(4,new Vector3(x,.13f,z*.51f),new Vector3(x,.18f,z*.51f),.048f,.048f,0,6);
                }
                Beam(stand,0,new Vector3(side*.39f,1.46f,0),new Vector3(.075f,.096f,.8f));
            }
            Beam(stand,0,new Vector3(0,1.545f,0),new Vector3(3.21f,.14f,.78f));
            for(int j=0;j<22;j++)Beam(stand,j%2==0?1:3,new Vector3((j-10.5f)*.14f,1.55f,-.396f),new Vector3(.14f,.095f,.013f));
            stand.Tube(5,Vector3.up*1.605f,Vector3.up*1.975f,.345f,.345f,.305f,32);
            stand.Tube(0,Vector3.up*1.94f,Vector3.up*1.99f,.37f,.37f,.3f,32);
            press.Gate=Node("Feed",new Vector3(0,1.82f,-.68f));
            Beam(stand,1,press.Gate.localPosition-Vector3.up*.12f,new Vector3(.76f,.06f,.64f));
            for(int i=-1;i<=1;i+=2)Beam(stand,0,press.Gate.localPosition+Vector3.right*i*.364f,new Vector3(.04f,.25f,.64f));
            Solid(press.Gate,Vector3.down*.12f,new Vector3(.76f,.06f,.64f));
            var frame=Node("Gantry",Vector3.zero);
            SetMesh(frame.gameObject,stand.Save("PressGantry"),palette);
            Solid(frame,Vector3.up*1.545f,new Vector3(3.21f,.14f,.78f));
            press.Socket=Node("Plate",Vector3.up*1.46f);
            for(int kind=1;kind<=2;kind++)
            {
                bool ribbon=kind==2;
                var plate=new B(6);
                Beam(plate,5,Vector3.zero,new Vector3(.71f,.055f,.71f));
                Beam(plate,ribbon?2:1,Vector3.back*.425f,new Vector3(.33f,.08f,.18f));
                for(int face=-1;face<=1;face+=2)
                for(int i=0;i<(ribbon?8:16);i++)
                {
                    Vector3 q=new Vector3((i%4-1.5f)*.099f,face*.028f,(i/4-(ribbon?.5f:1.5f))*.094f);
                    if(ribbon)Beam(plate,3,q,new Vector3(.074f,.004f,.019f));
                    else plate.Tube(3,q,q+Vector3.up*face*.003f,.019f,.019f,0,10);
                }
                var key=ribbon?"PressRibbon":"PressRound";
                var mesh=plate.Save(key);
                var item=Make(key,go=>{SetMesh(go,mesh,palette);Part<PressPlate>(go).Kind=kind;});
                spawn.Add(item);
                var visible=Child(press.Socket.gameObject,key);
                SetMesh(visible,mesh,palette);visible.SetActive(false);
                if(ribbon){a.WidePlate=item.gameObject;press.Wide=visible.transform;}
                else{a.RoundPlate=item.gameObject;press.Round=visible.transform;}
            }
            Solid(press.Socket,Vector3.back*.07f,new Vector3(.71f,.075f,.85f));
            var hammer=new B(6);
            Beam(hammer,0,Vector3.zero,new Vector3(1.26f,.105f,.62f));
            hammer.Tube(4,Vector3.down*.095f,Vector3.up*.05f,.295f,.295f);
            hammer.Tube(2,Vector3.up*.04f,Vector3.up*.2f,.277f,.277f);
            hammer.Tube(1,Vector3.up*.2f,Vector3.up*.212f,.19f,.19f);
            press.Hammer=Node("Hammer",Vector3.up*2.03f);
            SetMesh(press.Hammer.gameObject,hammer.Save("PressStriker"),palette);
            press.Pad=Solid(press.Hammer,Vector3.up*.07f,new Vector3(1.26f,.29f,.62f));
            var springs=new B(6);
            for(int side=-1;side<=1;side+=2)
            for(int z=-1;z<=1;z+=2)
            {
                Vector3 Coil(int i)=>new Vector3(side*.53f+.072f*Mathf.Cos(i*.52f),i*.00435f,z*.235f+.072f*Mathf.Sin(i*.52f));
                for(int i=0;i<84;i++)springs.Tube(0,Coil(i),Coil(i+1),.012f,.012f,0,6);
            }
            press.Spring=Node("Springs",Vector3.up*1.61f);SetMesh(press.Spring.gameObject,springs.Save("PressSprings"),palette);
            press.Plug=Node("Dough",new Vector3(0,1.72f,-.63f));
            SetMesh(press.Plug.gameObject,a.Steps[0],a.Dough);press.Plug.gameObject.SetActive(false);
            var blade=new B(6);
            Beam(blade,4,Vector3.zero,new Vector3(.065f,.018f,.63f));
            press.Blade=Node("Knife",new Vector3(.43f,1.405f,0));SetMesh(press.Blade.gameObject,blade.Save("PressCutoff"),palette);
            press.Dock=Part<CookwareDock>(Node("TrayDock",Vector3.up*.018f).gameObject);
            var dock=new SerializedObject(press.Dock);
            dock.FindProperty("_radius").floatValue=.6f;
            dock.FindProperty("_magnetRadius").floatValue=2.45f;
            dock.FindProperty("_heightAbove").floatValue=3.2f;
            dock.FindProperty("_heightBelow").floatValue=.38f;
            dock.FindProperty("_magnet").boolValue=true;
            dock.FindProperty("_instantSnap").boolValue=true;
            dock.FindProperty("_snapToFloor").boolValue=false;
            dock.FindProperty("_centerMouth").boolValue=true;
            dock.FindProperty("_mouthHeightLimit").objectReferenceValue=Node("Clearance",Vector3.up*1.36f);
            dock.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(press);EditorUtility.SetDirty(a);EditorSceneManager.MarkSceneDirty(root.scene);
            log.AppendLine("Пресс для лапши · Ramen_Impact_Press. Проверь свободное место перед станком и высоту пола.");
        }
    }
}
