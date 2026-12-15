using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEditor;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace CatCooks.Food
{
    internal static class FiloTestReport
    {
        [MenuItem("CatCooks/Диагностика/Пахлава — ZIP для разбора ошибок")]
        static void Save()
        {
            string path=EditorUtility.SaveFilePanel("Скрипты и состояние пахлавы",Directory.GetCurrentDirectory(),
                "Baklava_test_"+DateTime.Now.ToString("yyyyMMdd_HHmmss"),"zip");
            if(string.IsNullOrEmpty(path))return;
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string n in ("FiloFinish FiloServingView FiloLayers FiloPanView FiloProducts FiloLift FiloHand FiloMix BaklavaNut "+
                "FiloFinishSetup FiloAssemblySetup FiloHandSetup PlayerInteractor PlayerHand ScoopItem DessertPlate BakeTray BakeOven "+
                "DoughSheet DoughSheetCarry DoughSheetDump Cookware CookwareHeat CookwareSpill MilkCanItem SherbetTrayView "+
                "FoodDatabase CookRecipeBook FoodUnits CookwareAnalyzerHud SupplyPreset").Split(' '))names.Add(n+".cs");
            var log=new StringBuilder();
            log.AppendLine("CatCooks · проверка 243.9 · Unity "+Application.unityVersion);
            log.AppendLine("Сцена "+SceneManager.GetActiveScene().name+" · Play="+Application.isPlaying);
            var art=Resources.Load<FiloProducts>("Baklava/FiloProducts");
            log.AppendLine("Пахлава #"+(art!=null && art.Sweet!=null?art.Sweet.Id:0)+" · сироп #"+(art!=null && art.Syrup!=null?art.Syrup.Id:0));
            foreach(var c in Object.FindObjectsByType<Cookware>(FindObjectsInactive.Include,FindObjectsSortMode.None))
            {
                bool tray=c.TryGetComponent<BakeTray>(out var pan);
                bool plate=c.TryGetComponent<DessertPlate>(out var dp);
                bool pot=c.TryGetComponent<CookwareHeat>(out var heat);
                if(!tray && !plate && !pot && !c.TryGetComponent<BucketHandle>(out _) && c.GetComponent<SherbetTrayView>()==null &&
                    (c.Def==null || c.Def.Title!="Корыто"))continue;
                log.Append(c.name+" "+c.transform.position+" Def="+(c.Def!=null?c.Def.Title:"null")+" Inside="+(c.InsideVolume!=null?c.InsideVolume.GetType().Name:"null"));
                if(Application.isPlaying && c.IsSpawned)
                {
                    log.Append(" server="+c.IsServerInitialized+" total="+c.TotalCount+"/"+c.Capacity);
                    if(pot)log.Append(" °C="+heat.TemperatureC);
                    if(plate)log.Append(" plate="+dp.IsDone);
                    if(tray && pan is IFiloPan state)
                    {
                        int code=state.Layers247;
                        var s=new FiloStack(code);
                        log.Append(" code="+code+" "+(FiloFinish.Active(code)?FiloFinish.Describe(code):
                            "layer="+s.layer+" edges="+s.edges+" scraps="+s.offcuts+" filling="+s.cover+" cuts="+s.cut));
                    }
                    for(int i=0;i<c.ViewCount;i++)
                    {
                        var v=c.GetView(i);var db=FoodDatabase.Instance;
                        log.Append(" | #"+v.Product+" "+(db!=null?db.Get(v.Product)?.Title:"?")+" ×"+v.Count+" "+v.State);
                    }
                }
                log.AppendLine();
            }
            if(Application.isPlaying)
            {
                foreach(var o in BakeOven.All)if(o!=null)log.AppendLine("Печь "+o.name+" °C="+o.TemperatureC+" открыта="+o.DoorOpen);
                foreach(var sheet in DoughSheet.All)if(sheet!=null && sheet.Kind==DoughKind.Baklava && (object)sheet is IFiloRoll roll)
                    log.AppendLine("Фило · тонкое="+roll.Thin247+" порции на сервере="+roll.Amount247);
            }
            using(var file=new FileStream(path,FileMode.Create,FileAccess.Write))
            using(var zip=new ZipArchive(file,ZipArchiveMode.Create))
            {
                foreach(var p in Directory.GetFiles("Assets/Scripts","*.cs",SearchOption.AllDirectories))
                {
                    if(!names.Contains(Path.GetFileName(p)))continue;
                    using(var from=File.OpenRead(p))
                    using(var to=zip.CreateEntry(p.Replace('\\','/')).Open())from.CopyTo(to);
                }
                using(var writer=new StreamWriter(zip.CreateEntry("State.txt").Open(),Encoding.UTF8))writer.Write(log.ToString());
            }
            Debug.Log("[Пахлава] Локальный ZIP со скриптами и State.txt сохранён. Логи Console добавь отдельно.");
            EditorUtility.RevealInFinder(path);
        }
    }
}
