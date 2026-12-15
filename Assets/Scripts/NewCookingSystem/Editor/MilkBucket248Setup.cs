using UnityEditor;
using UnityEngine;
using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace CatCooks.Food
{
    internal static class MilkBucket248Setup
    {
        const string Mark="// CatCooks milk 248";
        static string Edit(string src,string from,string to)
        {
            string pattern=string.Join(@"\s+",Array.ConvertAll(Regex.Split(from.Trim(),@"\s+"),x=>Regex.Escape(x)));
            var hits=Regex.Matches(src,pattern);
            if(hits.Count!=1)throw new InvalidOperationException("Другая версия MilkCanItem.cs. Файл не изменён. Проверь "+from.Split('\n')[0]);
            return src.Remove(hits[0].Index,hits[0].Length).Insert(hits[0].Index,to.Replace("\r",""));
        }
        [MenuItem("CatCooks/Архив/Разовые установки/Молоко/1. Исправить наливание в ведро")]
        static void Install()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            var files=Directory.GetFiles("Assets/Scripts","MilkCanItem.cs",SearchOption.AllDirectories);
            if(files.Length!=1)throw new InvalidOperationException("Нужен один MilkCanItem.cs в Assets/Scripts");
            string file=files[0],raw=File.ReadAllText(file),src=raw.Replace("\r","");
            if(src.Contains(Mark)){Debug.Log("[Бидон] Исправление 248 уже установлено");return;}
            src=Edit(src,@"private void ServerPour()
        {
            if (!_pouring.Value || _milk == null || _tilt < _startTilt) return;
            if (!HasMilk) return;

            _pourAcc += Time.deltaTime * _pourRate * Flow01;
            while (_pourAcc >= 1f)
            {
                _pourAcc -= 1f;
                Deliver();
                if (!_infinite && _left.Value > 0) _left.Value = (ushort)(_left.Value - 1);
            }
        }

        private void Deliver()
        {
            if (!Trace(out Vector3 point, out Cookware direct)) return;
            Cookware cw = direct != null ? direct : NearestCookware(point);
            if (cw != null)
            {
                cw.ServerAddContent(_milk.Id, _milk.StartState, 1, 0);
                cw.ServerAgitate(0.35f);
                if (_log && cw.Def != null) Debug.Log($""[Бидон] +1 молоко в «{cw.Def.Title}»"", this);
                return;
            }
            if (_puddlePrefab != null)
            {
                LiquidPuddle.ServerAddAt(_puddlePrefab, _milk.Id, point, 1);
                if (_log) Debug.Log(""[Бидон] +1 молоко на пол"", this);
            }
        }",@"// CatCooks milk 248
        private readonly SyncVar<NetworkObject> _bucket248 = new SyncVar<NetworkObject>(null);
        private readonly SyncVar<byte> _result248 = new SyncVar<byte>(0);
        private float _next248, _valid248;
        private PlayerInteractor _player248;
        private bool _sent248;

        private static bool IsBucket248(Cookware c)
        {
            return c!=null && (c.TryGetComponent<BucketHandle>(out _) ||
                (c.Def!=null && (c.Def.Title==""Ведро"" || c.Def.name==""Cookware_Bucket"")));
        }

        private bool Clear248(Vector3 start,Vector3 mouth,Cookware target)
        {
            Vector3 delta=mouth-start;
            if(delta.sqrMagnitude<.0001f)return true;
            foreach(var h in Physics.RaycastAll(start,delta.normalized,delta.magnitude,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
            {
                var t=h.collider.transform;
                if(t.IsChildOf(transform) || t.IsChildOf(target.transform) ||
                    h.collider.GetComponentInParent<PlayerInteractor>()!=null ||
                    h.collider.GetComponentInParent<LiquidPuddle>()!=null)continue;
                return false;
            }
            return true;
        }

        private Cookware Bucket248(Vector3 eye,Vector3 aim)
        {
            if(!(aim.sqrMagnitude>.95f && aim.sqrMagnitude<1.05f))return null;
            aim.Normalize();
            Cookware best=null;
            float score=100f;
            foreach(var c in Cookware.All)
            {
                if(!IsBucket248(c) || !c.IsSpawned || !c.isActiveAndEnabled || c.transform.up.y<.55f)continue;
                Vector3 m=c.MouthPoint, delta=m-eye;
                float along=Vector3.Dot(delta,aim);
                if(!(along>.05f && along<=3.5f))continue;
                float r=.30f;
                if(c.InsideVolume!=null)
                {
                    Vector3 size=c.InsideVolume.bounds.extents;
                    r=Mathf.Clamp(Mathf.Max(size.x,size.z)+.10f,.26f,.48f);
                }
                float error=(delta-aim*along).magnitude;
                float rank=error/r+.04f*along;
                if(error>r || rank>=score || !Clear248(eye,m,c))continue;
                best=c;score=rank;
            }
            return best;
        }

        private void Aim248(bool pressing)
        {
            if(!pressing){_sent248=false;return;}
            if(_sent248 && Time.unscaledTime<_next248)return;
            _sent248=true;_next248=Time.unscaledTime+.12f;
            var eye=_player248!=null?_player248.AimOrigin:Camera.main!=null?Camera.main.transform:null;
            if(eye!=null)CmdBucket248(eye.position,eye.forward);
        }

        [ServerRpc(RequireOwnership=true)]
        private void CmdBucket248(Vector3 eye,Vector3 dir)
        {
            if(_holderServer==null || !((_holderServer.transform.position-eye).sqrMagnitude<9f))return;
            if(!_ownerWants){_ownerWants=true;RecomputePour();}
            var c=Bucket248(eye,dir);
            _valid248=Time.time+.45f;
            _bucket248.Value=c!=null?c.NetworkObject:null;
        }

        private Cookware Focus248()
        {
            var obj=_bucket248.Value;
            return obj!=null?obj.GetComponent<Cookware>():null;
        }

        private bool CanReach248(Cookware c,Vector3 lip)
        {
            Vector3 m=c.MouthPoint;
            return (lip-m).sqrMagnitude<=4f && lip.y>=m.y-.28f && c.transform.up.y>.55f &&
                Clear248(lip,m+Vector3.up*.03f,c);
        }

        private Vector3 Speed248(Vector3 sp,Vector3 dir)
        {
            var c=Focus248();
            if(c==null || !CanReach248(c,sp))return PourVelocity(dir);
            Vector3 delta=c.MouthPoint-sp;
            float t=Mathf.Clamp(Mathf.Sqrt(2f*Mathf.Max(.08f,-delta.y)/Mathf.Max(1f,-Physics.gravity.y*_streamWeight))+.07f,.22f,.65f);
            Vector3 velocity=delta/t-.5f*Physics.gravity*_streamWeight*t;
            return (velocity-_spoutVel*Mathf.Lerp(.85f,.45f,_streamSteady))/Mathf.Max(.05f,Profile.SpeedScale);
        }

        private void ServerPour()
        {
            if(!_ownerWants || _holderServer==null || Time.time>_valid248)
            {
                if(_bucket248.Value!=null)_bucket248.Value=null;
                if(_ownerWants && _valid248>0 && Time.time>_valid248+.6f)
                { _ownerWants=false;RecomputePour(); }
                if(!_ownerWants || _holderServer==null){_result248.Value=0;_pourAcc=0;return;}
            }
            if(!_pouring.Value || _tilt<_startTilt)return;
            if(_milk==null || _milk.Id==0){_result248.Value=5;return;}
            if(!HasMilk)return;
            _pourAcc+=Time.deltaTime*_pourRate*Flow01;
            while(_pourAcc>=1f && HasMilk)
            {
                _pourAcc-=1f;
                if(!Deliver248()){_pourAcc=0;break;}
                if(!_infinite)_left.Value=(ushort)(_left.Value-1);
            }
            if(!HasMilk)_pourAcc=0;
        }

        private bool Deliver248()
        {
            Cookware c=Focus248();
            if(c!=null)
            {
                PourOrigin(out Vector3 sp,out _,out _);
                if(!CanReach248(c,sp)){_result248.Value=4;return false;}
            }
            else
            {
                if(!Trace(out Vector3 land,out Cookware direct)){_result248.Value=3;return false;}
                c=direct!=null?direct:NearestCookware(land);
                if(c==null)
                {
                    if(_puddlePrefab==null){_result248.Value=3;return false;}
                    if(LiquidPuddle.ServerAddAt(_puddlePrefab,_milk.Id,land,1)==null){_result248.Value=3;return false;}
                    _result248.Value=2;
                    return true;
                }
            }
            if(!c.IsServerInitialized || c.Def==null){_result248.Value=6;return false;}
            if(c.FreeSpace<1){_result248.Value=7;return false;}
            int accepted=c.ServerAddContent(_milk.Id,_milk.StartState,1,0,false);
            if(accepted!=1){_result248.Value=8;return false;}
            c.ServerAgitate(.35f);
            _result248.Value=1;
            if(_log)Debug.Log($""[Бидон] +1 {_milk.Title} → {c.name} · {c.TotalCount}/{c.Capacity}"",c);
            return true;
        }

        private string Hint248()
        {
            if(_milk==null || _milk.Id==0)return ""Не задан продукт бидона"";
            if(!HasMilk)return ""Бидон пуст"";
            if(!_pouring.Value)return _duo.Value?""Для наливания оба держат ПКМ"":""Прицел на горловину ведра · удерживай ПКМ"";
            var c=Focus248();
            string target=c==null?"""":c.name+"" · ""+c.TotalCount+""/""+c.Capacity+"" · "";
            switch(_result248.Value)
            {
                case 1:return target+""Тара принимает ""+_milk.Title;
                case 2:return ""Струя на полу · наведи прицел на ведро"";
                case 3:return ""Струя не попала · расход остановлен"";
                case 4:return target+""Подойди ближе, подними горло бидона над ведром"";
                case 5:return ""Проверь ProductDef бидона"";
                case 6:return target+""Проверь Cookware и Def"";
                case 7:return target+""Тара полная"";
                case 8:return target+""Тара отклонила порцию"";
                default:return target+""Наклоняю бидон…"";
            }
        }");
            src=Edit(src,@"bool rmb = held && Input.GetMouseButton(1);",@"bool rmb = held && Input.GetMouseButton(1);
            Aim248(rmb);");
            src=Edit(src,@"_heldFrame = Time.frameCount;",@"_heldFrame = Time.frameCount;
            if(_player248==null || _fpcFor!=handAnchor)_player248=handAnchor.GetComponentInParent<PlayerInteractor>();");
            src=Edit(src,@"_ribbon.Tick(on, sp, PourVelocity(sdir),",@"_ribbon.Tick(on, sp, on ? Speed248(sp,sdir) : PourVelocity(sdir),");
            src=Edit(src,@"if (t == null) return;",@"if (t == null) return;
            t=Hint248()+""\n""+t;");
            src=Edit(src,@"Screen.height - 110f, w, 44f",@"Screen.height - 142f, w, 76f");
            src=Edit(src,@"bool on = _pouring.Value && _tilt >= _startTilt && HasMilk;",@"bool on = _pouring.Value && _tilt >= _startTilt && HasMilk && _milk!=null && _result248.Value!=4 && _result248.Value!=7 && _result248.Value!=6 && _result248.Value!=8;");
            string dir="MilkBackups/"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
            Directory.CreateDirectory(dir);
            File.Copy(file,dir+"/MilkCanItem.cs");
            if(raw.Contains("\r\n"))src=src.Replace("\n","\r\n");
            try{File.WriteAllText(file,src,new UTF8Encoding(true));}
            catch{File.Copy(dir+"/MilkCanItem.cs",file,true);throw;}
            AssetDatabase.Refresh();
            Debug.Log("[Бидон] 248 установлен. Копия: "+dir+"/MilkCanItem.cs");
        }
    }
}
