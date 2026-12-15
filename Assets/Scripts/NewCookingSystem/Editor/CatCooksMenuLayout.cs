using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace CatCooks.EditorTools
{
    internal static class CatCooksMenuLayout
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private const string Root = "Tools/Меню CatCooks/";
        [MenuItem(Root + "Упорядочить")]
        private static void Apply() => Change(false);
        [MenuItem(Root + "Вернуть прежние пункты")]
        private static void UndoLayout() => Change(true);

        private sealed class ChangeSet
        {
            public string File;
            public byte[] Before, After;
        }

        private static void Change(bool undo)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                EditorApplication.isUpdating || AssetDatabase.IsAssetImportWorkerProcess())
            {
                Debug.LogWarning("[CatCooks] Остановите игру и дождитесь завершения импорта.");
                return;
            }
            string project = Directory.GetParent(Application.dataPath).FullName;
            string backup = Path.Combine(project, "CatCooksMenuBackups", DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            var pending = new List<ChangeSet>();
            var conflicts = new List<string>();
            int edits = 0;
            foreach (var group in Rules().GroupBy(r => r[0]))
            {
                string relative = group.Key;
                string file = Path.Combine(project, relative);
                if (!File.Exists(file)) { conflicts.Add(relative); continue; }
                byte[] original = File.ReadAllBytes(file);
                // Decode the BOM as U+FEFF and retain it along with the exact original line endings.
                string text = Utf8.GetString(original);
                bool touched = false;
                foreach (string[] rule in group)
                {
                    string from = rule[undo ? 2 : 1], to = rule[undo ? 1 : 2];
                    int at = text.IndexOf(from, StringComparison.Ordinal);
                    int done = text.IndexOf(to, StringComparison.Ordinal);
                    if (at < 0 && done >= 0 && done == text.LastIndexOf(to, StringComparison.Ordinal)) continue;
                    if (at < 0 || done >= 0 || at != text.LastIndexOf(from, StringComparison.Ordinal))
                    {
                        conflicts.Add(relative + " — " + from);
                        break;
                    }
                    text = text.Substring(0, at) + to + text.Substring(at + from.Length);
                    touched = true;
                    edits++;
                }
                if (!touched) continue;
                if ((File.GetAttributes(file) & FileAttributes.ReadOnly) != 0) conflicts.Add(relative);
                pending.Add(new ChangeSet { File = relative, Before = original, After = Utf8.GetBytes(text) });
            }
            if (conflicts.Count > 0)
            {
                Debug.LogError("[CatCooks] Файлы отличаются от ожидаемых. Изменений нет.\n" + string.Join("\n", conflicts));
                return;
            }
            if (pending.Count == 0) { Debug.Log("[CatCooks] Этот вариант меню уже установлен."); return; }
            if (!EditorUtility.DisplayDialog("Меню CatCooks",
                $"Изменятся только регистрации команд ({edits}) в файлах C# ({pending.Count}). Сцены и префабы сохранятся без изменений.\n\nКопии исходников будут в CatCooksMenuBackups. После записи Unity перекомпилирует проект.",
                undo ? "Вернуть меню" : "Упорядочить", "Отмена")) return;

            foreach (var entry in pending)
            {
                string copy = Path.Combine(backup, entry.File + ".bak");
                Directory.CreateDirectory(Path.GetDirectoryName(copy));
                File.WriteAllBytes(copy, entry.Before);
            }
            var written = new List<ChangeSet>();
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var entry in pending)
                {
                    string file = Path.Combine(project, entry.File);
                    if (!File.ReadAllBytes(file).SequenceEqual(entry.Before))
                        throw new IOException("Во время установки изменён файл " + entry.File);
                    written.Add(entry);
                    File.WriteAllBytes(file, entry.After);
                    if (!File.ReadAllBytes(file).SequenceEqual(entry.After)) throw new IOException(entry.File);
                }
                Debug.Log($"[CatCooks] Меню обновлено. Файлов {written.Count}. Копии в {backup}");
            }
            catch (Exception error)
            {
                foreach (var entry in written)
                {
                    try { File.WriteAllBytes(Path.Combine(project, entry.File), entry.Before); }
                    catch (Exception restoreError) { Debug.LogException(restoreError); }
                }
                Debug.LogError($"[CatCooks] Запись прервана, выполнена попытка отката. Резервные копии в {backup}\n{error}");
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                AssetDatabase.Refresh();
            }
        }

        private static IEnumerable<string[]> Rules()
        {
            foreach (string line in Changes.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
                yield return line.TrimEnd('\r').Split('\t');
        }

        // Exact per-file substitutions, never a project-wide search-and-replace.
        private const string Changes = @"Assets/CatCooks/CatCircleWalker/Editor/CatWalkSetupWindow.cs	[MenuItem(""CatCooks/Кот/Ходьба по кругу: настроить (импорт + скрипт)…"", priority = 1000)]	[MenuItem(""CatCooks/Игра/Персонажи/Ходьба по кругу: настроить (импорт + скрипт)…"", priority = 1000)]
Assets/CatCooks/Crews/Editor/CCColliderProbe.cs	[MenuItem(""CatCooks/Бригады/Диагностика: невидимые коллайдеры (слой над полом)"", priority = 900)]	[MenuItem(""CatCooks/Диагностика/Бригады/Диагностика: невидимые коллайдеры (слой над полом)"", priority = 900)]
Assets/CatCooks/Crews/Editor/CCColliderProbe.cs	[MenuItem(""CatCooks/Бригады/Диагностика: что под камерой (луч вперёд и вниз)"", priority = 901)]	[MenuItem(""CatCooks/Диагностика/Бригады/Диагностика: что под камерой (луч вперёд и вниз)"", priority = 901)]
Assets/CatCooks/Crews/Editor/CCColliderProbe.cs	[MenuItem(""CatCooks/Бригады/Диагностика: видимый пол и физический (под камерой)"", priority = 902)]	[MenuItem(""CatCooks/Диагностика/Бригады/Диагностика: видимый пол и физический (под камерой)"", priority = 902)]
Assets/CatCooks/Crews/Editor/CCColliderProbe.cs	[MenuItem(""CatCooks/Бригады/Дом: точные коллайдеры — включить Read/Write моделям"", priority = 903)]	[MenuItem(""CatCooks/Стройка/Бригады/Дом: точные коллайдеры — включить Read-Write моделям"", priority = 903)]
Assets/CatCooks/Crews/Editor/CCCrewSetup.cs	[MenuItem(""CatCooks/Бригады/1. Стройка у выбранного дома"", priority = 1)]	[MenuItem(""CatCooks/Стройка/Бригады/1. Стройка у выбранного дома"", priority = 1)]
Assets/CatCooks/Crews/Editor/CCCrewSetup.cs	[MenuItem(""CatCooks/Бригады/2. Раздать сетевые id (после правок)"", priority = 2)]	[MenuItem(""CatCooks/Стройка/Бригады/2. Раздать сетевые id (после правок)"", priority = 2)]
Assets/CatCooks/Crews/Editor/CCCrewSetup.cs	[MenuItem(""CatCooks/Бригады/3. Добавить кота в бригаду выбранного прораба"", priority = 3)]	[MenuItem(""CatCooks/Стройка/Бригады/3. Добавить кота в бригаду выбранного прораба"", priority = 3)]
Assets/CatCooks/Crews/Editor/CCCrewSetup.cs	[MenuItem(""CatCooks/Бригады/4. Починить: стройку на крышу + материал котов"", priority = 4)]	[MenuItem(""CatCooks/Стройка/Бригады/4. Починить: стройку на крышу + материал котов"", priority = 4)]
Assets/CatCooks/Crews/Editor/CCCrewSetup.cs	[MenuItem(""CatCooks/Бригады/5. Краны бригад по углам дома"", priority = 5)]	[MenuItem(""CatCooks/Стройка/Бригады/5. Краны бригад по углам дома"", priority = 5)]
Assets/CatCooks/Crews/Editor/CCCrewSetup.cs	[MenuItem(""CatCooks/Бригады/6. Краны бригад из выделенных моделей"", priority = 6)]	[MenuItem(""CatCooks/Стройка/Бригады/6. Краны бригад из выделенных моделей"", priority = 6)]
Assets/CatCooks/Crews/Editor/CCCrewSetup.cs	[MenuItem(""CatCooks/Бригады/7. Склады деталей у кранов (убрать центральные)"", priority = 7)]	[MenuItem(""CatCooks/Стройка/Бригады/7. Склады деталей у кранов (убрать центральные)"", priority = 7)]
Assets/CatCooks/Crews/Editor/CCCrewSetupBosses.cs	[MenuItem(""CatCooks/Бригады/18. Начальство (ходят с чертежом)"", priority = 18)]	[MenuItem(""CatCooks/Стройка/Специалисты/18. Начальство (ходят с чертежом)"", priority = 18)]
Assets/CatCooks/Crews/Editor/CCCrewSetupConcrete.cs	[MenuItem(""CatCooks/Бригады/14. Бетонщики (у бетононасоса)"", priority = 14)]	[MenuItem(""CatCooks/Стройка/Специалисты/14. Бетонщики (у бетононасоса)"", priority = 14)]
Assets/CatCooks/Crews/Editor/CCCrewSetupHelpers.cs	[MenuItem(""CatCooks/Бригады/19. Подсобники и уборщики"", priority = 19)]	[MenuItem(""CatCooks/Стройка/Специалисты/19. Подсобники и уборщики"", priority = 19)]
Assets/CatCooks/Crews/Editor/CCCrewSetupPlumb.cs	[MenuItem(""CatCooks/Бригады/17. Сантехники (трубы подаёт кран)"", priority = 17)]	[MenuItem(""CatCooks/Стройка/Специалисты/17. Сантехники (трубы подаёт кран)"", priority = 17)]
Assets/CatCooks/Crews/Editor/CCCrewSetupPower.cs	[MenuItem(""CatCooks/Бригады/16. Электрики (столбы, провода, трансформатор)"", priority = 16)]	[MenuItem(""CatCooks/Стройка/Специалисты/16. Электрики (столбы, провода, трансформатор)"", priority = 16)]
Assets/CatCooks/Crews/Editor/CCCrewSetupScaffold.cs	[MenuItem(""CatCooks/Бригады/15. Леса и подъёмник (для каменщиков)"", priority = 15)]	[MenuItem(""CatCooks/Стройка/Специалисты/15. Леса и подъёмник (для каменщиков)"", priority = 15)]
Assets/CatCooks/Crews/Editor/CCCrewSetupV110.cs	[MenuItem(""CatCooks/Бригады/8. Больше бригад, инструменты, стремянки, кучи"", priority = 8)]	[MenuItem(""CatCooks/Стройка/Бригады/8. Больше бригад, инструменты, стремянки, кучи"", priority = 8)]
Assets/CatCooks/Crews/Editor/CCCrewSetupV110.cs	[MenuItem(""CatCooks/Бригады/9. Инструменты котов из папки"", priority = 9)]	[MenuItem(""CatCooks/Стройка/Бригады/9. Инструменты котов из папки"", priority = 9)]
Assets/CatCooks/Crews/Editor/CCCrewSetupV116.cs	[MenuItem(""CatCooks/Бригады/11. Бригады с ролями: по 4 кота на кран (с нуля)"", priority = 11)]	[MenuItem(""CatCooks/Стройка/Бригады/11. Бригады с ролями: по 4 кота на кран (с нуля)"", priority = 11)]
Assets/CatCooks/Crews/Editor/CCCrewSetupV116.cs	[MenuItem(""CatCooks/Бригады/10. Пересобрать бригады по кранам (с нуля)"", priority = 10)]	[MenuItem(""CatCooks/Стройка/Бригады/10. Пересобрать бригады по кранам (с нуля)"", priority = 10)]
Assets/CatCooks/Crews/Editor/CCCrewSetupV131.cs	[MenuItem(""CatCooks/Бригады/12. Снести всё бригадное и собрать заново (чисто)"", priority = 0)]	[MenuItem(""CatCooks/Архив/Пересборка бригад/12. Снести всё бригадное и собрать заново (чисто)"", priority = 0)]
Assets/CatCooks/Crews/Editor/CCCrewSetupV140.cs	[MenuItem(""CatCooks/Бригады/13. Каменщики: бригада, кучи кирпича и раствора, поддоны раствора у кранов"", priority = 0)]	[MenuItem(""CatCooks/Стройка/Специалисты/13. Каменщики: бригада, кучи кирпича и раствора, поддоны раствора у кранов"", priority = 0)]
Assets/CatCooks/Crews/Editor/CCGhostEditor.cs	[MenuItem(""CatCooks/Бригады/Обновить синий материал призраков"")]	[MenuItem(""CatCooks/Стройка/Бригады/Обновить синий материал призраков"")]
Assets/CatCooks/Level/City/Editor/CatCampPropsTool.cs	[MenuItem(""CatCooks/Застройка/Столовая и бытовки котов…"", priority = 962)]	[MenuItem(""CatCooks/Мир/Город/Столовая и бытовки котов…"", priority = 962)]
Assets/CatCooks/Level/City/Editor/CityAirEditor.cs	[MenuItem(""CatCooks/Застройка/Вход в метро"")]	[MenuItem(""CatCooks/Мир/Город/Вход в метро"")]
Assets/CatCooks/Level/City/Editor/CityAirEditor.cs	[MenuItem(""CatCooks/Застройка/Небо (самолёты, дирижабль, шары, птицы)"")]	[MenuItem(""CatCooks/Мир/Свет и стиль/Небо (самолёты, дирижабль, шары, птицы)"")]
Assets/CatCooks/Level/City/Editor/CityAtmosphereCleanup.cs	[MenuItem(""CatCooks/Застройка/Атмосфера: чистка папки"", priority = 960)]	[MenuItem(""CatCooks/Мир/Свет и стиль/Атмосфера: чистка папки"", priority = 960)]
Assets/CatCooks/Level/City/Editor/CityBackgroundTool.cs	[MenuItem(""CatCooks/Застройка/Фон: диагностика, облегчение, слияние…"", priority = 965)]	[MenuItem(""CatCooks/Мир/Оптимизация/Фон: диагностика, облегчение, слияние…"", priority = 965)]
Assets/CatCooks/Level/City/Editor/CityBlockGeneratorEditor.cs	[MenuItem(""CatCooks/Застройка/Окна ночью (мост к Day Cycle)"", priority = 911)]	[MenuItem(""CatCooks/Мир/Свет и стиль/Окна ночью (мост к Day Cycle)"", priority = 911)]
Assets/CatCooks/Level/City/Editor/CityBlockGeneratorEditor.cs	[MenuItem(""CatCooks/Застройка/Дальние пояса 3 и 4 (кольцо модулей + стена высоток)"", priority = 912)]	[MenuItem(""CatCooks/Мир/Застройка/Дальние пояса 3 и 4 (кольцо модулей + стена высоток)"", priority = 912)]
Assets/CatCooks/Level/City/Editor/CityBlockGeneratorEditor.cs	[MenuItem(""CatCooks/Застройка/Создать генератор застройки (рядом с сеткой плиток)"", priority = 910)]	[MenuItem(""CatCooks/Мир/Застройка/Создать генератор застройки (рядом с сеткой плиток)"", priority = 910)]
Assets/CatCooks/Level/City/Editor/CityDayTool.cs	[MenuItem(""CatCooks/Застройка/Сутки: собрать утро, закаты и ночи"", priority = 930)]	[MenuItem(""CatCooks/Мир/Свет и стиль/Сутки: собрать утро, закаты и ночи"", priority = 930)]
Assets/CatCooks/Level/City/Editor/CityDayTool.cs	[MenuItem(""CatCooks/Застройка/Небо: мультяшные облака (шейдер Sky Toon)"", priority = 931)]	[MenuItem(""CatCooks/Мир/Свет и стиль/Небо: мультяшные облака (шейдер Sky Toon)"", priority = 931)]
Assets/CatCooks/Level/City/Editor/CityDayTool.cs	[MenuItem(""CatCooks/Застройка/Небо: вернуть прежний шейдер"", priority = 932)]	[MenuItem(""CatCooks/Мир/Свет и стиль/Небо: вернуть прежний шейдер"", priority = 932)]
Assets/CatCooks/Level/City/Editor/CityHouseLodTool.cs	[MenuItem(""CatCooks/Застройка/Город: дома — облегчить (тени, LOD, окна)"", priority = 975)]	[MenuItem(""CatCooks/Мир/Оптимизация/Город: дома — облегчить (тени, LOD, окна)"", priority = 975)]
Assets/CatCooks/Level/City/Editor/CityHouseLodTool.cs	[MenuItem(""CatCooks/Застройка/Город: дома — тени только от крупных частей"", priority = 976)]	[MenuItem(""CatCooks/Мир/Оптимизация/Город: дома — тени только от крупных частей"", priority = 976)]
Assets/CatCooks/Level/City/Editor/CityHouseLodTool.cs	[MenuItem(""CatCooks/Застройка/Город: дома — авто-LOD (мелочь пропадает вдали)"", priority = 977)]	[MenuItem(""CatCooks/Мир/Оптимизация/Город: дома — авто-LOD (мелочь пропадает вдали)"", priority = 977)]
Assets/CatCooks/Level/City/Editor/CityHouseLodTool.cs	[MenuItem(""CatCooks/Застройка/Город: дома — снять авто-LOD"", priority = 979)]	[MenuItem(""CatCooks/Мир/Оптимизация/Город: дома — снять авто-LOD"", priority = 979)]
Assets/CatCooks/Level/City/Editor/CityHouseLodTool.cs	[MenuItem(""CatCooks/Застройка/Город: дома — окна: комнаты только вблизи"", priority = 978)]	[MenuItem(""CatCooks/Мир/Оптимизация/Город: дома — окна: комнаты только вблизи"", priority = 978)]
Assets/CatCooks/Level/City/Editor/CityLandmarkTool.cs	[MenuItem(""CatCooks/Застройка/Космическая башня: подсветка (выдели модель или дом)"", priority = 958)]	[MenuItem(""CatCooks/Мир/Город/Космическая башня: подсветка (выдели модель или дом)"", priority = 958)]
Assets/CatCooks/Level/City/Editor/CityLifeEditor.cs	[MenuItem(""CatCooks/Застройка/Город: свет пропсов — подключить (фонари, щиты, антенны)"", priority = 985)]	[MenuItem(""CatCooks/Мир/Свет и стиль/Город: свет пропсов — подключить (фонари, щиты, антенны)"", priority = 985)]
Assets/CatCooks/Level/City/Editor/CityLifeEditor.cs	[MenuItem(""CatCooks/Застройка/Город: свет пропсов — авто для новых: вкл или выкл"", priority = 986)]	[MenuItem(""CatCooks/Мир/Свет и стиль/Город: свет пропсов — авто для новых: вкл или выкл"", priority = 986)]
Assets/CatCooks/Level/City/Editor/CityLifeEditor.cs	[MenuItem(""CatCooks/Застройка/Город: голуби на крышах"", priority = 987)]	[MenuItem(""CatCooks/Мир/Город/Город: голуби на крышах"", priority = 987)]
Assets/CatCooks/Level/City/Editor/CityLifeEditor.cs	[MenuItem(""CatCooks/Застройка/Город: бельё на верёвках над дорогами"", priority = 988)]	[MenuItem(""CatCooks/Мир/Город/Город: бельё на верёвках над дорогами"", priority = 988)]
Assets/CatCooks/Level/City/Editor/CityLookTool.cs	[MenuItem(""CatCooks/Застройка/Стиль: тёплый сочный (как в референсе)"", priority = 920)]	[MenuItem(""CatCooks/Мир/Свет и стиль/Стиль: тёплый сочный (как в референсе)"", priority = 920)]
Assets/CatCooks/Level/City/Editor/CityLookTool.cs	[MenuItem(""CatCooks/Застройка/Стиль: мягкий приглушённый"", priority = 922)]	[MenuItem(""CatCooks/Мир/Свет и стиль/Стиль: мягкий приглушённый"", priority = 922)]
Assets/CatCooks/Level/City/Editor/CityLookTool.cs	[MenuItem(""CatCooks/Застройка/Стиль: вернуть материалы как было"", priority = 921)]	[MenuItem(""CatCooks/Мир/Свет и стиль/Стиль: вернуть материалы как было"", priority = 921)]
Assets/CatCooks/Level/City/Editor/CityModuleWindow.cs	[MenuItem(""CatCooks/Застройка/Модуль ближнего слоя (окно)"", priority = 939)]	[MenuItem(""CatCooks/Мир/Застройка/Модуль ближнего слоя (окно)"", priority = 939)]
Assets/CatCooks/Level/City/Editor/CityOptimizeTool.cs	[MenuItem(""CatCooks/Застройка/Город: оптимизация и красота — всё сразу"", priority = 970)]	[MenuItem(""CatCooks/Мир/Оптимизация/Город: оптимизация и красота — всё сразу"", priority = 970)]
Assets/CatCooks/Level/City/Editor/CityOptimizeTool.cs	[MenuItem(""CatCooks/Застройка/Город: тени — запечь карту высот (тени домов и затенение)"", priority = 971)]	[MenuItem(""CatCooks/Мир/Оптимизация/Город: тени — запечь карту высот (тени домов и затенение)"", priority = 971)]
Assets/CatCooks/Level/City/Editor/CityOptimizeTool.cs	[MenuItem(""CatCooks/Застройка/Город: дома — окклюзия и инстансинг"", priority = 972)]	[MenuItem(""CatCooks/Мир/Оптимизация/Город: дома — окклюзия и инстансинг"", priority = 972)]
Assets/CatCooks/Level/City/Editor/CityOptimizeTool.cs	[MenuItem(""CatCooks/Застройка/Город: URP — тени и GPU Resident Drawer"", priority = 973)]	[MenuItem(""CatCooks/Мир/Оптимизация/Город: URP — тени и GPU Resident Drawer"", priority = 973)]
Assets/CatCooks/Level/City/Editor/CityOptimizeTool.cs	[MenuItem(""CatCooks/Застройка/Город: тени — проверить и включить (ближние слои)"", priority = 974)]	[MenuItem(""CatCooks/Мир/Оптимизация/Город: тени — проверить и включить (ближние слои)"", priority = 974)]
Assets/CatCooks/Level/City/Editor/CityPropsEditor.cs	[MenuItem(""CatCooks/Застройка/Пропсы и машины (ближний слой)"")]	[MenuItem(""CatCooks/Мир/Город/Пропсы и машины (ближний слой)"")]
Assets/CatCooks/Level/City/Editor/CityRainEditor.cs	[MenuItem(""CatCooks/Застройка/Дождь: поставить в сцену"", priority = 950)]	[MenuItem(""CatCooks/Мир/Погода/Дождь: поставить в сцену"", priority = 950)]
Assets/CatCooks/Level/City/Editor/CityRainEditor.cs	[MenuItem(""CatCooks/Застройка/Зонт: поставить (курортный, раскрывается)"", priority = 951)]	[MenuItem(""CatCooks/Мир/Погода/Зонт: поставить (курортный, раскрывается)"", priority = 951)]
Assets/CatCooks/Level/City/Editor/CityRainEditor.cs	[MenuItem(""CatCooks/Застройка/Мокнет: отметить выделенное (модули этажа)"", priority = 952)]	[MenuItem(""CatCooks/Мир/Погода/Мокнет: отметить выделенное (модули этажа)"", priority = 952)]
Assets/CatCooks/Level/City/Editor/CityRainEditor.cs	[MenuItem(""CatCooks/Застройка/Мокнет: снять отметку с выделенного"", priority = 953)]	[MenuItem(""CatCooks/Мир/Погода/Мокнет: снять отметку с выделенного"", priority = 953)]
Assets/CatCooks/Level/City/Editor/CityRainEditor.cs	[MenuItem(""CatCooks/Застройка/Капает: отметить выделенное (балки, навесы)"", priority = 954)]	[MenuItem(""CatCooks/Мир/Погода/Капает: отметить выделенное (балки, навесы)"", priority = 954)]
Assets/CatCooks/Level/City/Editor/CityRainEditor.cs	[MenuItem(""CatCooks/Застройка/Шторм: поставить в сцену (молнии, порывы)"", priority = 955)]	[MenuItem(""CatCooks/Мир/Погода/Шторм: поставить в сцену (молнии, порывы)"", priority = 955)]
Assets/CatCooks/Level/City/Editor/CityRainEditor.cs	[MenuItem(""CatCooks/Застройка/Зима: поставить в сцену (лёд, снег, буран)"", priority = 956)]	[MenuItem(""CatCooks/Мир/Погода/Зима: поставить в сцену (лёд, снег, буран)"", priority = 956)]
Assets/CatCooks/Level/City/Editor/CityRainEditor.cs	[MenuItem(""CatCooks/Застройка/Град: поставить в сцену (градины, отскок, россыпь на полу)"", priority = 957)]	[MenuItem(""CatCooks/Мир/Погода/Град: поставить в сцену (градины, отскок, россыпь на полу)"", priority = 957)]
Assets/CatCooks/Level/City/Editor/CityRainEditor.cs	[MenuItem(""CatCooks/Застройка/Жара: поставить в сцену (марево, миражи, зной)"", priority = 958)]	[MenuItem(""CatCooks/Мир/Погода/Жара: поставить в сцену (марево, миражи, зной)"", priority = 958)]
Assets/CatCooks/Level/City/Editor/CityRainEditor.cs	[MenuItem(""CatCooks/Застройка/Туман: поставить в сцену (низкий, вокруг этажа, густой)"", priority = 959)]	[MenuItem(""CatCooks/Мир/Погода/Туман: поставить в сцену (низкий, вокруг этажа, густой)"", priority = 959)]
Assets/CatCooks/Level/City/Editor/CityRoadClosureEditor.cs	[MenuItem(""CatCooks/Застройка/Город: перекрёсток под кран (конусы, знаки, разворот машин)"", priority = 980)]	[MenuItem(""CatCooks/Мир/Город/Город: перекрёсток под кран (конусы, знаки, разворот машин)"", priority = 980)]
Assets/CatCooks/Level/City/Editor/CityWeatherTool.cs	[MenuItem(""CatCooks/Застройка/Погода ↔ стиль: связать (медленные переходы)"", priority = 941)]	[MenuItem(""CatCooks/Мир/Погода/Погода ↔ стиль: связать (медленные переходы)"", priority = 941)]
Assets/CatCooks/Level/City/Editor/CityWeatherTool.cs	[MenuItem(""CatCooks/Застройка/Погоды: собрать лестницу от ясного до урагана"", priority = 940)]	[MenuItem(""CatCooks/Мир/Погода/Погоды: собрать лестницу от ясного до урагана"", priority = 940)]
Assets/CatCooks/Level/City/Editor/CityWeatherTool.cs	[MenuItem(""CatCooks/Застройка/Погоды: добавить новые (не трогая старые)"", priority = 942)]	[MenuItem(""CatCooks/Мир/Погода/Погоды: добавить новые (не трогая старые)"", priority = 942)]
Assets/CatCooks/Level/City/Editor/CityWeatherTool.cs	[MenuItem(""CatCooks/Застройка/Погоды: исправить зелёную дымку в стилях"", priority = 941)]	[MenuItem(""CatCooks/Мир/Погода/Погоды: исправить зелёную дымку в стилях"", priority = 941)]
Assets/CatCooks/Level/TileGrid/Editor/TileGridGeneratorEditor.cs	[MenuItem(""CatCooks/Сетка плиток/Создать генератор (выдели модели в Project)"", priority = 900)]	[MenuItem(""CatCooks/Стройка/Сетка плиток/Создать генератор (выдели модели в Project)"", priority = 900)]
Assets/CatCooks/Level/TileGrid/Editor/TileGridGeneratorEditor.cs	[MenuItem(""CatCooks/Сетка плиток/Добавить генератор на выделенный объект"", priority = 901)]	[MenuItem(""CatCooks/Стройка/Сетка плиток/Добавить генератор на выделенный объект"", priority = 901)]
Assets/CatCooks/SiteUtilities/Pipes/Editor/CCColdPipeSetup.cs	[MenuItem(""CatCooks/Строительные сети/Обновить струи трёх труб"")]	[MenuItem(""CatCooks/Стройка/Сети/Обновить струи трёх труб"")]
Assets/CatCooks/SiteUtilities/Pipes/Editor/CCFixSceneNetworkIds.cs	[MenuItem(""CatCooks/Строительные сети/Починить сетевые ID в сцене (Арматура линии, выходы для шланга)"", priority = 200)]	[MenuItem(""CatCooks/Стройка/Сети/Починить сетевые ID в сцене (Арматура линии, выходы для шланга)"", priority = 200)]
Assets/CatCooks/SiteUtilities/Pipes/Editor/CCPipeHoseOutletSetup.cs	[MenuItem(""CatCooks/Строительные сети/Выход для шланга на торце трубы (выдели торец)"")]	[MenuItem(""CatCooks/Стройка/Сети/Выход для шланга на торце трубы (выдели торец)"")]
Assets/CatCooks/SiteUtilities/Pipes/Editor/CCUtilityBayWindow.cs	[MenuItem(""CatCooks/Строительные сети/Модули и трубы"")]	[MenuItem(""CatCooks/Стройка/Сети/Модули и трубы"")]
Assets/CatCooks/SiteUtilities/Power/Editor/CCPowerWorkshop.cs	[MenuItem(""CatCooks/Строительные сети/Электрика"")]	[MenuItem(""CatCooks/Стройка/Сети/Электрика"")]
Assets/CatCooks/Skyline/Editor/CatCooksSkylineGenerator.cs	[MenuItem(""CatCooks/Город/Генератор города (средний + дальний)"")]	[MenuItem(""CatCooks/Мир/Город/Генератор города (средний + дальний)"")]
Assets/CatCooks/etali/City/Editor/CityFloorGeneratorEditor.cs	[MenuItem(""CatCooks/Застройка/Этаж: поставить генератор рабочего этажа"", priority = 960)]	[MenuItem(""CatCooks/Мир/Застройка/Этаж: поставить генератор рабочего этажа"", priority = 960)]
Assets/CatCooks/etali/City/Editor/CityLevelSyncTool.cs	[MenuItem(""CatCooks/Застройка/Этажи: синхронизировать высоты (столовая, кирпич, стройка)"", priority = 964)]	[MenuItem(""CatCooks/Мир/Застройка/Этажи: синхронизировать высоты (столовая, кирпич, стройка)"", priority = 964)]
Assets/CatCooks/etali/City/Editor/CityModuleHouseEditor.cs	[MenuItem(""CatCooks/Застройка/Дом из модулей (кубиками): поставить"", priority = 961)]	[MenuItem(""CatCooks/Мир/Застройка/Дом из модулей (кубиками): поставить"", priority = 961)]
Assets/Scripts/Cooking/Editor/FoodFormWindow.cs	[MenuItem(""CatCooks/Редактор форм еды"")]	[MenuItem(""CatCooks/Кухня/Редактор форм еды"")]
Assets/Scripts/Cooking/Editor/FoodRegistryTools.cs	[MenuItem(""CatCooks/Пересобрать реестр еды"")]	[MenuItem(""CatCooks/Кухня/Пересобрать реестр еды"")]
Assets/Scripts/Cooking/Editor/FoodRegistryTools.cs	[MenuItem(""CatCooks/Проверить реестр еды"")]	[MenuItem(""CatCooks/Диагностика/Проверить реестр еды"")]
Assets/Scripts/Editor/CatCooksBaseLook.cs	[MenuItem(""CatCooks/Атмосфера/Основа цвета ▸ Тёплая"", false, 8)]	[MenuItem(""CatCooks/Мир/Атмосфера/Основа цвета ▸ Тёплая"", false, 8)]
Assets/Scripts/Editor/CatCooksBaseLook.cs	[MenuItem(""CatCooks/Атмосфера/Основа цвета ▸ Нейтральная"", false, 9)]	[MenuItem(""CatCooks/Мир/Атмосфера/Основа цвета ▸ Нейтральная"", false, 9)]
Assets/Scripts/Editor/CatCooksMassSetup.cs	[MenuItem(""CatCooks/Физика/1. Массы: проверка (ничего не меняет)"", priority = 1)]	[MenuItem(""CatCooks/Диагностика/Проверить массы"", priority = 1)]
Assets/Scripts/Editor/CatCooksMassSetup.cs	[MenuItem(""CatCooks/Физика/2. Массы: применить (префабы + открытые сцены)"", priority = 2)]	[MenuItem(""CatCooks/Игра/Физика/2. Массы: применить (префабы + открытые сцены)"", priority = 2)]
Assets/Scripts/Editor/CatCooksWarmSitePreset.cs	[MenuItem(""CatCooks/Атмосфера/Добавить пресет «Тёплая стройка»"", false, 7)]	[MenuItem(""CatCooks/Мир/Атмосфера/Добавить пресет «Тёплая стройка»"", false, 7)]
Assets/Scripts/Editor/CatCooksWarmSitePreset.cs	[MenuItem(""CatCooks/Атмосфера/Где лежат пресеты"", false, 11)]	[MenuItem(""CatCooks/Мир/Атмосфера/Где лежат пресеты"", false, 11)]
Assets/Scripts/Editor/FloorBaker.cs	[MenuItem(""CatCooks/Запекатель этажа"")]	[MenuItem(""CatCooks/Стройка/Запекатель этажа"")]
Assets/Scripts/Editor/ModulePivotTool.cs	[MenuItem(""CatCooks/Пивоты модулей"")]	[MenuItem(""CatCooks/Стройка/Пивоты модулей"")]
Assets/Scripts/Mobs/Editor/CCRatSetup.cs	[MenuItem(""CatCooks/Мобы/Крыса: поставить на стройку (перед камерой сцены)"")]	[MenuItem(""CatCooks/Игра/Персонажи/Крыса: поставить на стройку (перед камерой сцены)"")]
Assets/Scripts/NewCookingSystem/Build/Editor/CatCooksBuildSetup.cs	[MenuItem(""CatCooks/Стройка/1. Менеджер стройки в сцену"")]	[MenuItem(""CatCooks/Стройка/Оснащение/1. Менеджер стройки в сцену"")]
Assets/Scripts/NewCookingSystem/Build/Editor/CatCooksBuildSetup.cs	[MenuItem(""CatCooks/Стройка/2. Коробка гвоздей в сцену"")]	[MenuItem(""CatCooks/Стройка/Оснащение/2. Коробка гвоздей в сцену"")]
Assets/Scripts/NewCookingSystem/Build/Editor/CatCooksBuildSetup.cs	[MenuItem(""CatCooks/Стройка/4. Труба для колец макарон в сцену (резать пилой)"")]	[MenuItem(""CatCooks/Стройка/Оснащение/4. Труба для колец макарон в сцену (резать пилой)"")]
Assets/Scripts/NewCookingSystem/Build/Editor/CatCooksBuildSetup.cs	[MenuItem(""CatCooks/Стройка/5. Кольцо из трубы (объект для префаба)"")]	[MenuItem(""CatCooks/Стройка/Оснащение/5. Кольцо из трубы (объект для префаба)"")]
Assets/Scripts/NewCookingSystem/Build/Editor/CatCooksBuildSetup.cs	[MenuItem(""CatCooks/Стройка/3. Опалубка: устойчиво в руках, выливается при перевороте"")]	[MenuItem(""CatCooks/Стройка/Оснащение/3. Опалубка: устойчиво в руках, выливается при перевороте"")]
Assets/Scripts/NewCookingSystem/CatCooksFoodSetup.cs	[MenuItem(""CatCooks/Еда/Создать базу первого среза"", priority = 10)]	/* CatCooks duplicate registration: CatCooks/Еда/Создать базу первого среза */
Assets/Scripts/NewCookingSystem/CatCooksFoodSetup.cs	[MenuItem(""CatCooks/Еда/Проверить таблицу"", priority = 11)]	/* CatCooks duplicate registration: CatCooks/Еда/Проверить таблицу */
Assets/Scripts/NewCookingSystem/CatCooksPourSetup.cs	[MenuItem(""CatCooks/Струи/1. Подключить шейдеры"", priority = 1)]	/* CatCooks duplicate registration: CatCooks/Струи/1. Подключить шейдеры */
Assets/Scripts/NewCookingSystem/CatCooksPourSetup.cs	[MenuItem(""CatCooks/Струи/2. Настроить выделенное (бидон, ведро)"", priority = 2)]	/* CatCooks duplicate registration: CatCooks/Струи/2. Настроить выделенное (бидон, ведро) */
Assets/Scripts/NewCookingSystem/CatCooksPourSetup.cs	[MenuItem(""CatCooks/Струи/2. Настроить выделенное (бидон, ведро)"", true)]	/* CatCooks duplicate registration: CatCooks/Струи/2. Настроить выделенное (бидон, ведро) (validate) */
Assets/Scripts/NewCookingSystem/CatCooksPourSetup.cs	[MenuItem(""CatCooks/Струи/3. Витрина струй в сцене"", priority = 3)]	/* CatCooks duplicate registration: CatCooks/Струи/3. Витрина струй в сцене */
Assets/Scripts/NewCookingSystem/CatCooksPourSetup.cs	[MenuItem(""CatCooks/Струи/4. Найти старую систему жидкостей (перед удалением)"", priority = 20)]	/* CatCooks duplicate registration: CatCooks/Струи/4. Найти старую систему жидкостей (перед удалением) */
Assets/Scripts/NewCookingSystem/CatCooksSubRecipes.cs	[MenuItem(""CatCooks/Еда/Создать полуфабрикаты и рецепты"", priority = 12)]	/* CatCooks duplicate registration: CatCooks/Еда/Создать полуфабрикаты и рецепты */
Assets/Scripts/NewCookingSystem/CatCooksSubRecipes.cs	[MenuItem(""CatCooks/Еда/Проверить рецепты"", priority = 13)]	/* CatCooks duplicate registration: CatCooks/Еда/Проверить рецепты */
Assets/Scripts/NewCookingSystem/Editor/BaklavaSetup.cs	[MenuItem(""CatCooks/Пахлава/1. Орехи, доставка и фило"")]	[MenuItem(""CatCooks/Блюда/Пахлава/1. Орехи, доставка и фило"")]
Assets/Scripts/NewCookingSystem/Editor/CatCooksAlaskaSetup.cs	[MenuItem(""CatCooks/Десерты/0. Аляска на глаз — переписать рецепты по соотношениям"", priority = 99)]	[MenuItem(""CatCooks/Архив/Аляска/0. Аляска на глаз — переписать рецепты по соотношениям"", priority = 99)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksAlmondSackSetup.cs	[MenuItem(""CatCooks/Макарон/3б. Мешок миндальной муки в сцену"", priority = 123)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Макарон/3б. Мешок миндальной муки в сцену"", priority = 123)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksAnyCookwareSetup.cs	[MenuItem(""CatCooks/Еда/Тара: принимать ВСЁ (выдели тару)"", priority = 15)]	[MenuItem(""CatCooks/Архив/Массовые изменения/Тара: принимать ВСЁ (выдели тару)"", priority = 15)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksAnyCookwareSetup.cs	[MenuItem(""CatCooks/Еда/Тара: принимать ВСЁ — вся тара в сцене"", priority = 16)]	[MenuItem(""CatCooks/Архив/Массовые изменения/Тара: принимать ВСЁ — вся тара в сцене"", priority = 16)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBBQSetup.cs	[MenuItem(""CatCooks/Барбекю/1. Продукты и рецепты"", priority = 140)]	[MenuItem(""CatCooks/Блюда/Гриль/Барбекю/1. Продукты и рецепты"", priority = 140)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBBQSetup.cs	[MenuItem(""CatCooks/Барбекю/2. Рёбра в сцену (пласт + одно ребро)"", priority = 141)]	[MenuItem(""CatCooks/Блюда/Гриль/Барбекю/2. Рёбра в сцену (пласт + одно ребро)"", priority = 141)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBBQSetup.cs	[MenuItem(""CatCooks/Барбекю/3. Бутылки и банки в сцену (с этикетками)"", priority = 142)]	[MenuItem(""CatCooks/Блюда/Гриль/Барбекю/3. Бутылки и банки в сцену (с этикетками)"", priority = 142)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBBQSetup.cs	[MenuItem(""CatCooks/Барбекю/3б. Мешок коричневого сахара (выдели мешок сахара)"", priority = 143)]	[MenuItem(""CatCooks/Блюда/Гриль/Барбекю/3б. Мешок коричневого сахара (выдели мешок сахара)"", priority = 143)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBBQSetup.cs	[MenuItem(""CatCooks/Барбекю/4. Клещи (выдели модель или сделаю)"", priority = 144)]	[MenuItem(""CatCooks/Блюда/Гриль/Барбекю/4. Клещи (выдели модель или сделаю)"", priority = 144)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBBQSetup.cs	[MenuItem(""CatCooks/Барбекю/5. Пульверизатор (выдели модель или сделаю)"", priority = 145)]	[MenuItem(""CatCooks/Блюда/Гриль/Барбекю/5. Пульверизатор (выдели модель или сделаю)"", priority = 145)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBBQSetup.cs	[MenuItem(""CatCooks/Барбекю/6. Кисть (выдели модель или сделаю строительную)"", priority = 146)]	[MenuItem(""CatCooks/Блюда/Гриль/Барбекю/6. Кисть (выдели модель или сделаю строительную)"", priority = 146)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBBQSetup.cs	[MenuItem(""CatCooks/Барбекю/7. Электрорубанок (выдели модель или сделаю)"", priority = 147)]	[MenuItem(""CatCooks/Блюда/Гриль/Барбекю/7. Электрорубанок (выдели модель или сделаю)"", priority = 147)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBBQSetup.cs	[MenuItem(""CatCooks/Барбекю/8. Соусы и специи в выделенной таре (вёдра, кастрюля, ковш)"", priority = 148)]	[MenuItem(""CatCooks/Блюда/Гриль/Барбекю/8. Соусы и специи в выделенной таре (вёдра, кастрюля, ковш)"", priority = 148)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBBQSetup.cs	[MenuItem(""CatCooks/Барбекю/9. Связать префабы рёбер и тушу (выдели тушу)"", priority = 149)]	[MenuItem(""CatCooks/Блюда/Гриль/Барбекю/9. Связать префабы рёбер и тушу (выдели тушу)"", priority = 149)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBBQSetup.cs	[MenuItem(""CatCooks/Барбекю/10. Проверить барбекю"", priority = 150)]	[MenuItem(""CatCooks/Блюда/Гриль/Барбекю/10. Проверить барбекю"", priority = 150)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBorschSetup.cs	[MenuItem(Root + ""1. Сковорода — настроить выделенную"", priority = 230)]	[MenuItem(""CatCooks/Блюда/Основные/Борщ/1. Сковорода — настроить выделенную"", priority = 230)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBorschSetup.cs	[MenuItem(Root + ""2. Продукты и правила (свёкла, капуста, лавр, масло, сало, горелка)"", priority = 231)]	[MenuItem(""CatCooks/Блюда/Основные/Борщ/2. Продукты и правила (свёкла, капуста, лавр, масло, сало, горелка)"", priority = 231)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBorschSetup.cs	[MenuItem(Root + ""3. Настроить выделенные (свёкла, капуста)"", priority = 232)]	[MenuItem(""CatCooks/Блюда/Основные/Борщ/3. Настроить выделенные (свёкла, капуста)"", priority = 232)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBorschSetup.cs	[MenuItem(Root + ""4. Капуста — простая модель в сцену (если своей нет)"", priority = 233)]	[MenuItem(""CatCooks/Блюда/Основные/Борщ/4. Капуста — простая модель в сцену (если своей нет)"", priority = 233)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBorschSetup.cs	[MenuItem(Root + ""5. Бутылка масла и баночка лавра — в сцену"", priority = 234)]	[MenuItem(""CatCooks/Блюда/Основные/Борщ/5. Бутылка масла и баночка лавра — в сцену"", priority = 234)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBorschSetup.cs	[MenuItem(Root + ""7. Шаг 4: томатная паста и зажарка (продукты, правила, сковорода на 40)"", priority = 236)]	[MenuItem(""CatCooks/Блюда/Основные/Борщ/7. Шаг 4: томатная паста и зажарка (продукты, правила, сковорода на 40)"", priority = 236)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBorschSetup.cs	[MenuItem(Root + ""8. Сало и голяшка — модели в сцену (потом сохранить префабами)"", priority = 237)]	[MenuItem(""CatCooks/Блюда/Основные/Борщ/8. Сало и голяшка — модели в сцену (потом сохранить префабами)"", priority = 237)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBorschSetup.cs	[MenuItem(Root + ""9. Туши: ронять сало и голяшку префабами (выдели оба префаба в Project)"", priority = 238)]	[MenuItem(""CatCooks/Блюда/Основные/Борщ/9. Туши: ронять сало и голяшку префабами (выдели оба префаба в Project)"", priority = 238)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBorschSetup.cs	[MenuItem(Root + ""10. Помидор — настроить выделенный (чистый / грязный / гнилой)"", priority = 239)]	[MenuItem(""CatCooks/Блюда/Основные/Борщ/10. Помидор — настроить выделенный (чистый или грязный или гнилой)"", priority = 239)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBorschSetup.cs	[MenuItem(Root + ""11. Кастрюля-суп: куски плавают и варятся (выдели кастрюлю)"", priority = 240)]	[MenuItem(""CatCooks/Блюда/Основные/Борщ/11. Кастрюля-суп: куски плавают и варятся (выдели кастрюлю)"", priority = 240)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBorschSetup.cs	[MenuItem(Root + ""12. Шаг 5: борщ в кастрюле (продукт, правила)"", priority = 241)]	[MenuItem(""CatCooks/Блюда/Основные/Борщ/12. Шаг 5: борщ в кастрюле (продукт, правила)"", priority = 241)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBorschSetup.cs	[MenuItem(Root + ""13. Шаг 6: масло чесночное, затирка, пампушки (продукты и правила)"", priority = 242)]	[MenuItem(""CatCooks/Блюда/Основные/Борщ/13. Шаг 6: масло чесночное, затирка, пампушки (продукты и правила)"", priority = 242)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBorschSetup.cs	[MenuItem(Root + ""14. Пампушка — заготовка куска в сцену (из префаба теста бетономешалки)"", priority = 243)]	[MenuItem(""CatCooks/Блюда/Основные/Борщ/14. Пампушка — заготовка куска в сцену (из префаба теста бетономешалки)"", priority = 243)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBorschSetup.cs	[MenuItem(Root + ""15. Шпатели: ПКМ — пампушка (выдели префаб Pampushka_Piece в Project)"", priority = 244)]	[MenuItem(""CatCooks/Блюда/Основные/Борщ/15. Шпатели: ПКМ — пампушка (выдели префаб Pampushka_Piece в Project)"", priority = 244)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBorschSetup.cs	[MenuItem(Root + ""16. Глубокая миска для борща — в сцену"", priority = 245)]	[MenuItem(""CatCooks/Блюда/Основные/Борщ/16. Глубокая миска для борща — в сцену"", priority = 245)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBorschSetup.cs	[MenuItem(Root + ""6. Проверка"", priority = 235)]	[MenuItem(""CatCooks/Блюда/Основные/Борщ/6. Проверка"", priority = 235)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBreadAutoSetup.cs	[MenuItem(""CatCooks/Хлеб/Авто: бетономешалка (выдели её)"", priority = 90)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Хлеб/Авто: бетономешалка (выдели её)"", priority = 90)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBreadAutoSetup.cs	[MenuItem(""CatCooks/Хлеб/Духовка: подключить компоненты (выдели корень)"", priority = 91)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Хлеб/Духовка: подключить компоненты (выдели корень)"", priority = 91)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBreadMoldSetup.cs	[MenuItem(""CatCooks/Хлеб/5. Авто: формы и хлеб (выдели формы и модели хлеба)"", priority = 84)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Хлеб/5. Авто: формы и хлеб (выдели формы и модели хлеба)"", priority = 84)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBreadSetup.cs	[MenuItem(""CatCooks/Хлеб/1. Создать продукты, рецепт и материалы"", priority = 80)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Хлеб/1. Создать продукты, рецепт и материалы"", priority = 80)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBreadSetup.cs	[MenuItem(""CatCooks/Хлеб/2. Добавить тесто в выделенную тару (бетономешалка)"", priority = 81)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Хлеб/2. Добавить тесто в выделенную тару (бетономешалка)"", priority = 81)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBreadSetup.cs	[MenuItem(""CatCooks/Хлеб/4. Настроить выделенные"", priority = 83)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Хлеб/4. Настроить выделенные"", priority = 83)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBreadSetup.cs	[MenuItem(""CatCooks/Хлеб/3. Проверить хлеб"", priority = 82)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Хлеб/3. Проверить хлеб"", priority = 82)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBrisketSetup.cs	[MenuItem(Root + ""1. Продукты и рецепт «Руб для брискета»"", priority = 160)]	[MenuItem(""CatCooks/Блюда/Гриль/Брискет/1. Продукты и рецепт «Руб для брискета»"", priority = 160)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBrisketSetup.cs	[MenuItem(Root + ""2. Брискет в сцену (кусок + ломтик)"", priority = 161)]	[MenuItem(""CatCooks/Блюда/Гриль/Брискет/2. Брискет в сцену (кусок + ломтик)"", priority = 161)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBrisketSetup.cs	[MenuItem(Root + ""3. Рулон пенофола (выдели модель или сделаю)"", priority = 162)]	[MenuItem(""CatCooks/Блюда/Гриль/Брискет/3. Рулон пенофола (выдели модель или сделаю)"", priority = 162)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBrisketSetup.cs	[MenuItem(Root + ""4. Бутылка горчицы (и остальные бутылки — обновить)"", priority = 163)]	[MenuItem(""CatCooks/Блюда/Гриль/Брискет/4. Бутылка горчицы (и остальные бутылки — обновить)"", priority = 163)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBrisketSetup.cs	[MenuItem(Root + ""5. Связать: брискет → ломтик, говяжья туша → брискет"", priority = 164)]	[MenuItem(""CatCooks/Блюда/Гриль/Брискет/5. Связать: брискет → ломтик, говяжья туша → брискет"", priority = 164)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBrisketSetup.cs	[MenuItem(Root + ""6. Проверить брискет"", priority = 165)]	[MenuItem(""CatCooks/Блюда/Гриль/Брискет/6. Проверить брискет"", priority = 165)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBubbleIconsSetup.cs	[MenuItem(""CatCooks/Облачка/1. Список картинок + временные заготовки"", priority = 400)]	[MenuItem(""CatCooks/Игра/Облачка/1. Список картинок + временные заготовки"", priority = 400)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBucketModelSwap.cs	[MenuItem(""CatCooks/Кулинария/Ведро: заменить модель…"", priority = 301)]	[MenuItem(""CatCooks/Кухня/Тара/Ведро: заменить модель…"", priority = 301)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksBucketModelSwap.cs	[MenuItem(""CatCooks/Кулинария/Банка: заменить модель…"", priority = 302)]	[MenuItem(""CatCooks/Кухня/Тара/Банка: заменить модель…"", priority = 302)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCarcassSetup.cs	[MenuItem(Root + ""1. Продукты частей и стейков + настройки"", priority = 20)]	[MenuItem(""CatCooks/Кухня/Мясо/Новые туши/1. Продукты частей и стейков + настройки"", priority = 20)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCarcassSetup.cs	[MenuItem(Root + ""2. Свиная туша в сцену"", priority = 21)]	[MenuItem(""CatCooks/Кухня/Мясо/Новые туши/2. Свиная туша в сцену"", priority = 21)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCarcassSetup.cs	[MenuItem(Root + ""3. Говяжья туша в сцену"", priority = 22)]	[MenuItem(""CatCooks/Кухня/Мясо/Новые туши/3. Говяжья туша в сцену"", priority = 22)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCarcassSetup.cs	[MenuItem(Root + ""4. Заготовка общего куска MeatCut (сохрани префабом)"", priority = 23)]	[MenuItem(""CatCooks/Кухня/Мясо/Новые туши/4. Заготовка общего куска MeatCut (сохрани префабом)"", priority = 23)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCarcassSetup.cs	[MenuItem(Root + ""5а. Полка: все части свинины по отдельности"", priority = 24)]	[MenuItem(""CatCooks/Кухня/Мясо/Новые туши/5а. Полка: все части свинины по отдельности"", priority = 24)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCarcassSetup.cs	[MenuItem(Root + ""5б. Полка: все части говядины по отдельности"", priority = 25)]	[MenuItem(""CatCooks/Кухня/Мясо/Новые туши/5б. Полка: все части говядины по отдельности"", priority = 25)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCarcassSetup.cs	[MenuItem(Root + ""6. Связать префаб MeatCut, рёбра и кости с тушами"", priority = 26)]	[MenuItem(""CatCooks/Кухня/Мясо/Новые туши/6. Связать префаб MeatCut, рёбра и кости с тушами"", priority = 26)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCarcassSetup.cs	[MenuItem(Root + ""8. Обновить ВСЕ туши: новые меши + части на места (сцена и префабы)"", priority = 28)]	[MenuItem(""CatCooks/Кухня/Мясо/Новые туши/8. Обновить ВСЕ туши: новые меши + части на места (сцена и префабы)"", priority = 28)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCarcassSetup.cs	[MenuItem(Root + ""7. Проверить"", priority = 27)]	[MenuItem(""CatCooks/Кухня/Мясо/Новые туши/7. Проверить"", priority = 27)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCartCookwareSetup.cs	[MenuItem(""CatCooks/Тачка/НОВАЯ тачка-тара (выдели тачку в сцене)"")]	[MenuItem(""CatCooks/Техника/Тачка/НОВАЯ тачка-тара (выдели тачку в сцене)"")]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCartCookwareSetup.cs	[MenuItem(""CatCooks/Тачка/Тачка с физикой и мини-игрой + груз (выдели тачку)"")]	[MenuItem(""CatCooks/Техника/Тачка/Тачка с физикой и мини-игрой + груз (выдели тачку)"")]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCartCookwareSetup.cs	[MenuItem(""CatCooks/Тачка/Убрать тару (выдели тачку)"")]	[MenuItem(""CatCooks/Техника/Тачка/Убрать тару (выдели тачку)"")]
Assets/Scripts/NewCookingSystem/Editor/CatCooksChocolateMoldSetup.cs	[MenuItem(""CatCooks/Шоколад/5. Форма для плитки в сцену"", priority = 74)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Шоколад/5. Форма для плитки в сцену"", priority = 74)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksChocolateMoldSetup.cs	[MenuItem(""CatCooks/Шоколад/6. Плитка шоколада (объект для префаба)"", priority = 75)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Шоколад/6. Плитка шоколада (объект для префаба)"", priority = 75)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksChocolateMoldSetup.cs	[MenuItem(""CatCooks/Шоколад/7. Проверить форму и плитку"", priority = 76)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Шоколад/7. Проверить форму и плитку"", priority = 76)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksChocolateMoldSetup.cs	[MenuItem(""CatCooks/Шоколад/8. Вид шоколада: текстуры, форма, ковш"", priority = 77)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Шоколад/8. Вид шоколада: текстуры, форма, ковш"", priority = 77)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksChocolateSetup.cs	[MenuItem(""CatCooks/Шоколад/1. Создать продукты и рецепты"", priority = 70)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Шоколад/1. Создать продукты и рецепты"", priority = 70)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksChocolateSetup.cs	[MenuItem(""CatCooks/Шоколад/2. Добавить пасту в выделенную тару"", priority = 71)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Шоколад/2. Добавить пасту в выделенную тару"", priority = 71)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksChocolateSetup.cs	[MenuItem(""CatCooks/Шоколад/4. Настроить выделенные (боб, зёрна)"", priority = 73)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Шоколад/4. Настроить выделенные (боб, зёрна)"", priority = 73)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksChocolateSetup.cs	[MenuItem(""CatCooks/Шоколад/3. Проверить шоколад"", priority = 72)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Шоколад/3. Проверить шоколад"", priority = 72)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksChurrosFinishSetup.cs	[MenuItem(""CatCooks/Чуррос/4. Посыпка, шоколад и подача"", false, 40)]	[MenuItem(""CatCooks/Блюда/Чуррос/4. Посыпка, шоколад и подача"", false, 40)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksChurrosPipingSetup.cs	[MenuItem(""CatCooks/Чуррос/2. Шприц и жарка"", false, 20)]	[MenuItem(""CatCooks/Блюда/Чуррос/2. Шприц и жарка"", false, 20)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksChurrosStages.cs	[MenuItem(""CatCooks/Чуррос/1б. Поставка для теста"", false, 11)]	[MenuItem(""CatCooks/Блюда/Чуррос/1б. Поставка для теста"", false, 11)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksChurrosStages.cs	[MenuItem(Menu, false, 10)]	[MenuItem(""CatCooks/Блюда/Чуррос/1. Заварное тесто в кастрюле"", false, 10)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCinnamonSetup.cs	[MenuItem(""CatCooks/Чуррос/3. Корица"", false, 30)]	[MenuItem(""CatCooks/Блюда/Чуррос/3. Корица"", false, 30)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCodStages.cs	[MenuItem(Menu + ""1. Треска, разделка и доставка"", false, 10)]	[MenuItem(""CatCooks/Блюда/Фиш энд чипс/1. Треска, разделка и доставка"", false, 10)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCodStages.cs	[MenuItem(Menu + ""1б. Доставка набора Фритюр"", false, 15)]	[MenuItem(""CatCooks/Блюда/Фиш энд чипс/1б. Доставка набора Фритюр"", false, 15)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCodStages.cs	[MenuItem(Menu + ""2. Кляр и обмакивание клещами"", false, 20)]	[MenuItem(""CatCooks/Блюда/Фиш энд чипс/2. Кляр и обмакивание клещами"", false, 20)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCodStages.cs	[MenuItem(Menu + ""3. Жарка на сковороде"", false, 30)]	[MenuItem(""CatCooks/Блюда/Фиш энд чипс/3. Жарка на сковороде"", false, 30)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCodStages.cs	[MenuItem(Menu + ""4. Подача и оценка"", false, 40)]	[MenuItem(""CatCooks/Блюда/Фиш энд чипс/4. Подача и оценка"", false, 40)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCutletsSetup.cs	[MenuItem(Root + ""1. Продукты и правила (мякиш, хлебная масса, фарш для котлет, отбитый)"", priority = 300)]	[MenuItem(""CatCooks/Блюда/Основные/Котлеты/1. Продукты и правила (мякиш, хлебная масса, фарш для котлет, отбитый)"", priority = 300)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCutletsSetup.cs	[MenuItem(Root + ""2. Тара: бить кувалдой — отбить фарш (выдели ведро/банку)"", priority = 301)]	[MenuItem(""CatCooks/Блюда/Основные/Котлеты/2. Тара: бить кувалдой — отбить фарш (выдели ведро или банку)"", priority = 301)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCutletsSetup.cs	[MenuItem(Root + ""4. Котлета — заготовка в сцену (потом сохранить префабом)"", priority = 303)]	[MenuItem(""CatCooks/Блюда/Основные/Котлеты/4. Котлета — заготовка в сцену (потом сохранить префабом)"", priority = 303)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCutletsSetup.cs	[MenuItem(Root + ""5. Назначить префаб котлеты (выдели префаб Cutlet_Piece в Project)"", priority = 304)]	[MenuItem(""CatCooks/Блюда/Основные/Котлеты/5. Назначить префаб котлеты (выдели префаб Cutlet_Piece в Project)"", priority = 304)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCutletsSetup.cs	[MenuItem(Root + ""6. Мешок панировочных сухарей — в сцену"", priority = 305)]	[MenuItem(""CatCooks/Блюда/Основные/Котлеты/6. Мешок панировочных сухарей — в сцену"", priority = 305)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCutletsSetup.cs	[MenuItem(Root + ""7. Тарелка — подача и звёзды (выдели тарелку)"", priority = 306)]	[MenuItem(""CatCooks/Блюда/Основные/Котлеты/7. Тарелка — подача и звёзды (выдели тарелку)"", priority = 306)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksCutletsSetup.cs	[MenuItem(Root + ""3. Проверка"", priority = 302)]	[MenuItem(""CatCooks/Блюда/Основные/Котлеты/3. Проверка"", priority = 302)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksDessertSetup.cs	[MenuItem(""CatCooks/Десерты/1. Создать продукты и рецепты (бисквит, меренга)"", priority = 100)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Аляска/1. Создать продукты и рецепты (бисквит, меренга)"", priority = 100)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksDessertSetup.cs	[MenuItem(""CatCooks/Десерты/2. Добавить массы в выделенную тару (ведро, кастрюля, опалубка)"", priority = 101)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Аляска/2. Добавить массы в выделенную тару (ведро, кастрюля, опалубка)"", priority = 101)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksDessertSetup.cs	[MenuItem(""CatCooks/Десерты/2б. Банки и ящики без жидкости — добавить LiquidAnchor (выдели)"", priority = 101)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Аляска/2б. Банки и ящики без жидкости — добавить LiquidAnchor (выдели)"", priority = 101)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksDessertSetup.cs	[MenuItem(""CatCooks/Десерты/3. Сделать опалубку в сцене (деревянная, во всю решётку)"", priority = 102)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Аляска/3. Сделать опалубку в сцене (деревянная, во всю решётку)"", priority = 102)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksDessertSetup.cs	[MenuItem(""CatCooks/Десерты/3б. Настроить свою модель опалубки (выдели её)"", priority = 103)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Аляска/3б. Настроить свою модель опалубки (выдели её)"", priority = 103)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksDessertSetup.cs	[MenuItem(""CatCooks/Десерты/3в. Опалубка: подогнать под масштаб (выдели её)"", priority = 103)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Аляска/3в. Опалубка: подогнать под масштаб (выдели её)"", priority = 103)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksDessertSetup.cs	[MenuItem(""CatCooks/Десерты/4. Пласт бисквита (режется на кубики) + кубик (выдели опалубку)"", priority = 104)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Аляска/4. Пласт бисквита (режется на кубики) + кубик (выдели опалубку)"", priority = 104)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksDessertSetup.cs	[MenuItem(""CatCooks/Десерты/6. Витрина Аляски (вид сборки)"", priority = 106)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Аляска/6. Витрина Аляски (вид сборки)"", priority = 106)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksDessertSetup.cs	[MenuItem(""CatCooks/Десерты/7. Тарелка для Аляски — сделать в сцене (стиль «стройка»)"", priority = 107)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Аляска/7. Тарелка для Аляски — сделать в сцене (стиль «стройка»)"", priority = 107)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksDessertSetup.cs	[MenuItem(""CatCooks/Десерты/7в. Тарелка «стройка» — просто тарелка (для любых блюд)"", priority = 107)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Аляска/7в. Тарелка «стройка» — просто тарелка (для любых блюд)"", priority = 107)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksDessertSetup.cs	[MenuItem(""CatCooks/Десерты/7б. Тарелка для Аляски — настроить свою модель (выдели)"", priority = 107)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Аляска/7б. Тарелка для Аляски — настроить свою модель (выдели)"", priority = 107)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksDessertSetup.cs	[MenuItem(""CatCooks/Десерты/5. Проверить десерты"", priority = 105)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Аляска/5. Проверить десерты"", priority = 105)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksEaterSetup.cs	[MenuItem(""CatCooks/Коты-едоки/1. Сделать кота-едока (выдели модель кота в сцене)"", priority = 400)]	[MenuItem(""CatCooks/Игра/Персонажи/1. Сделать кота-едока (выдели модель кота в сцене)"", priority = 400)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksFireFxSetup.cs	[MenuItem(""CatCooks/Огонь и жар/1. Включить Opaque Texture (для марева)"", priority = 85)]	[MenuItem(""CatCooks/Кухня/Огонь и жар/1. Включить Opaque Texture (для марева)"", priority = 85)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksFireFxSetup.cs	[MenuItem(""CatCooks/Огонь и жар/2. Добавить шейдеры в сборку (пламя, марево, горение)"", priority = 86)]	[MenuItem(""CatCooks/Кухня/Огонь и жар/2. Добавить шейдеры в сборку (пламя, марево, горение)"", priority = 86)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksFireFxSetup.cs	[MenuItem(""CatCooks/Огонь и жар/3. Горение: добавить на выделенные продукты"", priority = 87)]	[MenuItem(""CatCooks/Кухня/Огонь и жар/3. Горение: добавить на выделенные продукты"", priority = 87)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksFireFxSetup.cs	[MenuItem(""CatCooks/Огонь и жар/4. Горение: какао (боб и зёрна) во всём проекте"", priority = 88)]	[MenuItem(""CatCooks/Кухня/Огонь и жар/4. Горение: какао (боб и зёрна) во всём проекте"", priority = 88)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksFlourSetup.cs	[MenuItem(""CatCooks/Вещества/3. Мука: кучка-пудра + мешки как у сахара"", priority = 92)]	[MenuItem(""CatCooks/Кухня/Вещества/3. Мука: кучка-пудра + мешки как у сахара"", priority = 92)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksFoodBrowser.cs	[MenuItem(""CatCooks/Еда/Кухонная книга"", priority = 1)]	[MenuItem(""CatCooks/Кухня/Кухонная книга"", priority = 1)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksFoodDiagnostics.cs	[MenuItem(""CatCooks/Еда/ДИАГНОСТИКА — почему пусто"", priority = 0)]	[MenuItem(""CatCooks/Архив/Тестовая база/ДИАГНОСТИКА — почему пусто"", priority = 0)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksFoodDiagnostics.cs	[MenuItem(""CatCooks/Еда/ДИАГНОСТИКА — создать один тестовый продукт"", priority = 2)]	[MenuItem(""CatCooks/Архив/Тестовая база/ДИАГНОСТИКА — создать один тестовый продукт"", priority = 2)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksFoodSetup.cs	[MenuItem(""CatCooks/Еда/Создать базу первого среза"", priority = 10)]	[MenuItem(""CatCooks/Архив/Первичная настройка/Создать базу первого среза"", priority = 10)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksFoodSetup.cs	[MenuItem(""CatCooks/Еда/Проверить таблицу"", priority = 11)]	[MenuItem(""CatCooks/Диагностика/Проверить таблицу"", priority = 11)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGnocchiSetup.cs	[MenuItem(Root + ""1. Каток (выдели модель катка)"", priority = 180)]	[MenuItem(""CatCooks/Блюда/Основные/Ньокки/1. Каток (выдели модель катка)"", priority = 180)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGnocchiSetup.cs	[MenuItem(Root + ""2. Рулон гидроизоляции (выдели модель или сделаю)"", priority = 181)]	[MenuItem(""CatCooks/Блюда/Основные/Ньокки/2. Рулон гидроизоляции (выдели модель или сделаю)"", priority = 181)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGnocchiSetup.cs	[MenuItem(Root + ""4. Ком теста в сцену — ньокки"", priority = 183)]	[MenuItem(""CatCooks/Блюда/Основные/Ньокки/4. Ком теста в сцену — ньокки"", priority = 183)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGnocchiSetup.cs	[MenuItem(Root + ""4б. Ком теста в сцену — пельмени"", priority = 183)]	[MenuItem(""CatCooks/Блюда/Основные/Ньокки/4б. Ком теста в сцену — пельмени"", priority = 183)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGnocchiSetup.cs	[MenuItem(Root + ""5. Мука на инструмент (выдели кувалду)"", priority = 184)]	[MenuItem(""CatCooks/Блюда/Основные/Ньокки/5. Мука на инструмент (выдели кувалду)"", priority = 184)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGnocchiSetup.cs	[MenuItem(Root + ""6. Заготовка куска теста (для нарезки)"", priority = 185)]	[MenuItem(""CatCooks/Блюда/Основные/Ньокки/6. Заготовка куска теста (для нарезки)"", priority = 185)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGnocchiSetup.cs	[MenuItem(Root + ""7. Назначить выделенный префаб куска всем тестам"", priority = 186)]	[MenuItem(""CatCooks/Блюда/Основные/Ньокки/7. Назначить выделенный префаб куска всем тестам"", priority = 186)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGnocchiSetup.cs	[MenuItem(Root + ""8. Продукт «Ньокки» (для варки)"", priority = 187)]	[MenuItem(""CatCooks/Блюда/Основные/Ньокки/8. Продукт «Ньокки» (для варки)"", priority = 187)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGnocchiSetup.cs	[MenuItem(Root + ""10. Соус и сыр: продукты и рецепт"", priority = 190)]	[MenuItem(""CatCooks/Блюда/Основные/Ньокки/10. Соус и сыр: продукты и рецепт"", priority = 190)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGnocchiSetup.cs	[MenuItem(Root + ""10е. Сыр — обновить вид (текстуры, меш дольки)"", priority = 195)]	[MenuItem(""CatCooks/Блюда/Основные/Ньокки/10е. Сыр — обновить вид (текстуры, меш дольки)"", priority = 195)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGnocchiSetup.cs	[MenuItem(Root + ""10б. Долька сыра — заготовка для префаба"", priority = 191)]	[MenuItem(""CatCooks/Блюда/Основные/Ньокки/10б. Долька сыра — заготовка для префаба"", priority = 191)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGnocchiSetup.cs	[MenuItem(Root + ""10г. Головка сыра — в сцену (пилить пилой / бензопилой)"", priority = 193)]	[MenuItem(""CatCooks/Блюда/Основные/Ньокки/10г. Головка сыра — в сцену (пилить пилой или бензопилой)"", priority = 193)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGnocchiSetup.cs	[MenuItem(Root + ""10д. Назначить выделенный префаб дольки всем головкам сыра"", priority = 194)]	[MenuItem(""CatCooks/Блюда/Основные/Ньокки/10д. Назначить выделенный префаб дольки всем головкам сыра"", priority = 194)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGnocchiSetup.cs	[MenuItem(Root + ""10в. Пучок шалфея — настроить (выдели модель пучка)"", priority = 192)]	[MenuItem(""CatCooks/Блюда/Основные/Ньокки/10в. Пучок шалфея — настроить (выдели модель пучка)"", priority = 192)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGnocchiSetup.cs	[MenuItem(Root + ""11. Тарелка — научить ньокки (выдели свою тарелку, где делали Аляску)"", priority = 196)]	[MenuItem(""CatCooks/Блюда/Основные/Ньокки/11. Тарелка — научить ньокки (выдели свою тарелку, где делали Аляску)"", priority = 196)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGnocchiSetup.cs	[MenuItem(Root + ""3. Проверить каток и рулон"", priority = 182)]	[MenuItem(""CatCooks/Блюда/Основные/Ньокки/3. Проверить каток и рулон"", priority = 182)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGrinder2Setup.cs	[MenuItem(Root + ""1. Станция: новый измельчитель + бочка-корыто сзади"", priority = 1)]	[MenuItem(""CatCooks/Кухня/Оборудование/Измельчитель/1. Станция: новый измельчитель + бочка-корыто сзади"", priority = 1)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGrinder2Setup.cs	[MenuItem(Root + ""2. Только бочка-корыто (у камеры сцены)"", priority = 2)]	[MenuItem(""CatCooks/Кухня/Оборудование/Измельчитель/2. Только бочка-корыто (у камеры сцены)"", priority = 2)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGrinder2Setup.cs	[MenuItem(Root + ""3. Сделать физичными + точка для тары (обновить, не пересобирая)"", priority = 3)]	[MenuItem(""CatCooks/Кухня/Оборудование/Измельчитель/3. Сделать физичными + точка для тары (обновить, не пересобирая)"", priority = 3)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGrinder2Setup.cs	[MenuItem(Root + ""4. Большие весы (под бочку-корыто, у камеры сцены)"", priority = 4)]	[MenuItem(""CatCooks/Кухня/Оборудование/Измельчитель/4. Большие весы (под бочку-корыто, у камеры сцены)"", priority = 4)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGrinder2Setup.cs	[MenuItem(Root + ""5. Поставка: лук и хлеб к мясу по весу (все пресеты)"", priority = 5)]	[MenuItem(""CatCooks/Кухня/Оборудование/Измельчитель/5. Поставка: лук и хлеб к мясу по весу (все пресеты)"", priority = 5)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGrinder2Setup.cs	[MenuItem(Root + ""6. Бочка-корыто: вместимость по объёму (единая мерка)"", priority = 6)]	[MenuItem(""CatCooks/Кухня/Оборудование/Измельчитель/6. Бочка-корыто: вместимость по объёму (единая мерка)"", priority = 6)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksGrinder2Setup.cs	[MenuItem(Root + ""7. Вся тара: вместимость по объёму (единая мерка)"", priority = 7)]	[MenuItem(""CatCooks/Кухня/Оборудование/Измельчитель/7. Вся тара: вместимость по объёму (единая мерка)"", priority = 7)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksHeapFit.cs	[MenuItem(""CatCooks/Тара/Горку — внутрь формы тары (выделенные или все)"", priority = 60)]	[MenuItem(""CatCooks/Кухня/Тара/Горку — внутрь формы тары (выделенные или все)"", priority = 60)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksHeldLayerSetup.cs	[MenuItem(""CatCooks/Рука/Слой HeldOverlay (предмет поверх мира)"")]	[MenuItem(""CatCooks/Игра/Рука/Слой HeldOverlay (предмет поверх мира)"")]
Assets/Scripts/NewCookingSystem/Editor/CatCooksHotSauceDoctor.cs	[MenuItem(""CatCooks/Острый соус/3. Проверить всё для соуса"", priority = 62)]	[MenuItem(""CatCooks/Блюда/Гриль/Острый соус/3. Проверить всё для соуса"", priority = 62)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksHotSauceSetup.cs	[MenuItem(""CatCooks/Острый соус/1. Создать продукты и рецепт"", priority = 60)]	[MenuItem(""CatCooks/Блюда/Гриль/Острый соус/1. Создать продукты и рецепт"", priority = 60)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksHotSauceSetup.cs	[MenuItem(""CatCooks/Острый соус/2. Добавить жидкости в выделенную тару"", priority = 61)]	[MenuItem(""CatCooks/Блюда/Гриль/Острый соус/2. Добавить жидкости в выделенную тару"", priority = 61)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksKitchenPlay.cs	[MenuItem(""CatCooks/Плов/2г. Запустить тест кухни без Steam"", false, 123)]	[MenuItem(""CatCooks/Диагностика/Запустить тест кухни без Steam"", false, 123)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksKroshkaNests.cs	[MenuItem(""CatCooks/Крошка-картошка/3. Места для гнёзд на решётке духовки + рулон пенофола"", priority = 362)]	[MenuItem(""CatCooks/Блюда/Основные/Крошка-картошка/3. Места для гнёзд на решётке духовки + рулон пенофола"", priority = 362)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksKroshkaNotch.cs	[MenuItem(""CatCooks/Крошка-картошка/4. Надрез сверху: печёную картошку пила надрезает (шкала глубины)"", priority = 363)]	[MenuItem(""CatCooks/Блюда/Основные/Крошка-картошка/4. Надрез сверху: печёную картошку пила надрезает (шкала глубины)"", priority = 363)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksKroshkaPlate.cs	[MenuItem(""CatCooks/Крошка-картошка/5. Тарелка: подача и звёзды (выдели тарелку или все в сцене)"", priority = 364)]	[MenuItem(""CatCooks/Блюда/Основные/Крошка-картошка/5. Тарелка: подача и звёзды (выдели тарелку или все в сцене)"", priority = 364)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksKroshkaSetup.cs	[MenuItem(""CatCooks/Крошка-картошка/2. Продукты: печёная картошка, масло из сливок, тёртый сыр"", priority = 361)]	[MenuItem(""CatCooks/Блюда/Основные/Крошка-картошка/2. Продукты: печёная картошка, масло из сливок, тёртый сыр"", priority = 361)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksKroshkaSupply.cs	[MenuItem(""CatCooks/Крошка-картошка/1. Доставка: картофель, сливки (на масло), сыр, соль, укроп — гарнир к шашлыку"", priority = 360)]	[MenuItem(""CatCooks/Блюда/Основные/Крошка-картошка/1. Доставка: картофель, сливки (на масло), сыр, соль, укроп — гарнир к шашлыку"", priority = 360)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksKvassSetup.cs	[MenuItem(""CatCooks/Квас/1. Ломти хлеба и сухари"", priority = 376)]	[MenuItem(""CatCooks/Блюда/Напитки/Квас/1. Ломти хлеба и сухари"", priority = 376)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksKvassSetup.cs	[MenuItem(""CatCooks/Квас/2. Замес, подсказки и доставка (End)"", priority = 377)]	[MenuItem(""CatCooks/Блюда/Напитки/Квас/2. Замес, подсказки и доставка (End)"", priority = 377)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksKvassSetup.cs	[MenuItem(""CatCooks/Квас/3. Брожение и выдержка"", priority = 378)]	[MenuItem(""CatCooks/Блюда/Напитки/Квас/3. Брожение и выдержка"", priority = 378)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksKvassSetup.cs	[MenuItem(""CatCooks/Квас/4. Жидкая бурда и цвет кваса"", priority = 379)]	[MenuItem(""CatCooks/Блюда/Напитки/Квас/4. Жидкая бурда и цвет кваса"", priority = 379)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksMacaronSetup.cs	[MenuItem(""CatCooks/Макарон/1. Создать продукты и рецепты"", priority = 120)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Макарон/1. Создать продукты и рецепты"", priority = 120)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksMacaronSetup.cs	[MenuItem(""CatCooks/Макарон/2. Массы в выделенную тару (вёдра, кастрюля)"", priority = 121)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Макарон/2. Массы в выделенную тару (вёдра, кастрюля)"", priority = 121)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksMacaronSetup.cs	[MenuItem(""CatCooks/Макарон/3. Грохот в сцену (строительное сито)"", priority = 123)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Макарон/3. Грохот в сцену (строительное сито)"", priority = 123)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksMacaronSetup.cs	[MenuItem(""CatCooks/Макарон/4. Шприц в сцену (мешок для затирки)"", priority = 124)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Макарон/4. Шприц в сцену (мешок для затирки)"", priority = 124)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksMacaronSetup.cs	[MenuItem(""CatCooks/Макарон/5. Противень с кольцами в сцену (под решётку духовки)"", priority = 125)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Макарон/5. Противень с кольцами в сцену (под решётку духовки)"", priority = 125)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksMacaronSetup.cs	[MenuItem(""CatCooks/Макарон/6. Скорлупка макарон (объект для префаба)"", priority = 126)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Макарон/6. Скорлупка макарон (объект для префаба)"", priority = 126)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksMacaronSetup.cs	[MenuItem(""CatCooks/Макарон/7. Проверить макарон"", priority = 127)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Макарон/7. Проверить макарон"", priority = 127)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksMeasuresWindow.cs	[MenuItem(MenuPath, priority = 300)]	[MenuItem(""CatCooks/Кухня/Меры/Новые меры: тара, мастерки, рецепты…"", priority = 300)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksMeatSetup.cs	[MenuItem(""CatCooks/Мясо/Настроить выделенную тушу"", priority = 1)]	[MenuItem(""CatCooks/Кухня/Мясо/Настроить выделенную тушу"", priority = 1)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksMeatSetup.cs	[MenuItem(""CatCooks/Мясо/Префабы костей из выделенного набора"", priority = 2)]	[MenuItem(""CatCooks/Кухня/Мясо/Префабы костей из выделенного набора"", priority = 2)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksMeatSetup.cs	[MenuItem(""CatCooks/Мясо/Создать префаб кости (запасной)"", priority = 3)]	[MenuItem(""CatCooks/Кухня/Мясо/Создать префаб кости (запасной)"", priority = 3)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksMixSetup.cs	[MenuItem(""CatCooks/Еда/Создать «Смесь для мороженого»"", priority = 40)]	[MenuItem(""CatCooks/Архив/Первичная настройка/Создать «Смесь для мороженого»"", priority = 40)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksMixerBatterSetup.cs	[MenuItem(""CatCooks/Хлеб/Бетономешалка: точка для тары + уровень пониже (выдели её)"", priority = 92)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Хлеб/Бетономешалка: точка для тары + уровень пониже (выдели её)"", priority = 92)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksMorsServeSetup.cs	[MenuItem(""CatCooks/Морс/8. Носик жёлоба — точка струи по модели (выдели бетоновоз)"", priority = 327)]	[MenuItem(""CatCooks/Блюда/Напитки/Морс/8. Носик жёлоба — точка струи по модели (выдели бетоновоз)"", priority = 327)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksMorsServeSetup.cs	[MenuItem(""CatCooks/Морс/7. Кружки ×12 (рядом с выделенным)"", priority = 326)]	[MenuItem(""CatCooks/Блюда/Напитки/Морс/7. Кружки ×12 (рядом с выделенным)"", priority = 326)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksMorsSetup.cs	[MenuItem(Root + ""1. Продукты и рецепты (давленая клюква, сок, жмых, отвар, морс и ошибки)"", priority = 320)]	[MenuItem(""CatCooks/Блюда/Напитки/Морс/1. Продукты и рецепты (давленая клюква, сок, жмых, отвар, морс и ошибки)"", priority = 320)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksMorsSetup.cs	[MenuItem(Root + ""0. Рюмка бетона — полная настройка тары (выдели рюмку в сцене)"", priority = 319)]	[MenuItem(""CatCooks/Блюда/Напитки/Морс/0. Рюмка бетона — полная настройка тары (выдели рюмку в сцене)"", priority = 319)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksMorsSetup.cs	[MenuItem(Root + ""4. Бетономешалка — варка (выдели бетоновоз)"", priority = 323)]	[MenuItem(""CatCooks/Блюда/Напитки/Морс/4. Бетономешалка — варка (выдели бетоновоз)"", priority = 323)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksMorsSetup.cs	[MenuItem(Root + ""2. Рюмка-давильня + горсть клюквы (выдели рюмку в сцене)"", priority = 321)]	[MenuItem(""CatCooks/Блюда/Напитки/Морс/2. Рюмка-давильня + горсть клюквы (выдели рюмку в сцене)"", priority = 321)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksOrloffSetup.cs	[MenuItem(Root + ""1. Продукты и правила (шампиньоны, тимьян, мускат, корейка, дюксель, субиз)"", priority = 260)]	[MenuItem(""CatCooks/Блюда/Основные/Орлов/1. Продукты и правила (шампиньоны, тимьян, мускат, корейка, дюксель, субиз)"", priority = 260)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksOrloffSetup.cs	[MenuItem(Root + ""2. Шампиньон — модель в сцену"", priority = 261)]	[MenuItem(""CatCooks/Блюда/Основные/Орлов/2. Шампиньон — модель в сцену"", priority = 261)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksOrloffSetup.cs	[MenuItem(Root + ""3. Баночки тимьяна и мускатного ореха — в сцену"", priority = 262)]	[MenuItem(""CatCooks/Блюда/Основные/Орлов/3. Баночки тимьяна и мускатного ореха — в сцену"", priority = 262)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksOrloffSetup.cs	[MenuItem(Root + ""4. Телячья корейка — модель в сцену (потом сохранить префабом)"", priority = 263)]	[MenuItem(""CatCooks/Блюда/Основные/Орлов/4. Телячья корейка — модель в сцену (потом сохранить префабом)"", priority = 263)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksOrloffSetup.cs	[MenuItem(Root + ""5. Туши: ронять телячью корейку (выдели префаб Veal_Loin в Project)"", priority = 264)]	[MenuItem(""CatCooks/Блюда/Основные/Орлов/5. Туши: ронять телячью корейку (выдели префаб Veal_Loin в Project)"", priority = 264)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksOrloffSetup.cs	[MenuItem(Root + ""7. Шаг 2: ру, бешамель, соус морне (продукты)"", priority = 266)]	[MenuItem(""CatCooks/Блюда/Основные/Орлов/7. Шаг 2: ру, бешамель, соус морне (продукты)"", priority = 266)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksOrloffSetup.cs	[MenuItem(Root + ""8. Шаги 3–7: телятина, сборка, духовка, подача (выдели префаб Veal_Loin)"", priority = 267)]	[MenuItem(""CatCooks/Блюда/Основные/Орлов/8. Шаги 3–7: телятина, сборка, духовка, подача (выдели префаб Veal_Loin)"", priority = 267)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksOrloffSetup.cs	[MenuItem(Root + ""6. Проверка"", priority = 265)]	[MenuItem(""CatCooks/Блюда/Основные/Орлов/6. Проверка"", priority = 265)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksOvenBarrelBuilder.cs	[MenuItem(""CatCooks/Хлеб/Духовка-бочка: коллайдеры низа и решётка"", priority = 92)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Хлеб/Духовка-бочка: коллайдеры низа и решётка"", priority = 92)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPastaPumpSetup.cs	[MenuItem(Root + ""1. Растворонасос с фильерами — модель в сцену"", priority = 280)]	[MenuItem(""CatCooks/Блюда/Основные/Паста/1. Растворонасос с фильерами — модель в сцену"", priority = 280)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPelmeniSetup.cs	[MenuItem(Root + ""1. Продукты и рецепты (тесто, начинка)"", priority = 200)]	[MenuItem(""CatCooks/Блюда/Основные/Пельмени/1. Продукты и рецепты (тесто, начинка)"", priority = 200)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPelmeniSetup.cs	[MenuItem(Root + ""2. Ком теста из тары (бетономешалка, ведро)"", priority = 201)]	[MenuItem(""CatCooks/Блюда/Основные/Пельмени/2. Ком теста из тары (бетономешалка, ведро)"", priority = 201)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPelmeniSetup.cs	[MenuItem(Root + ""2б. Пробный ком пельменного теста в сцену (без замеса)"", priority = 201)]	[MenuItem(""CatCooks/Блюда/Основные/Пельмени/2б. Пробный ком пельменного теста в сцену (без замеса)"", priority = 201)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPelmeniSetup.cs	[MenuItem(Root + ""4. Ведро-вырубка (выдели ведро в сцене)"", priority = 203)]	[MenuItem(""CatCooks/Блюда/Основные/Пельмени/4. Ведро-вырубка (выдели ведро в сцене)"", priority = 203)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPelmeniSetup.cs	[MenuItem(Root + ""5. Пучок укропа — настроить (выдели модель пучка)"", priority = 204)]	[MenuItem(""CatCooks/Блюда/Основные/Пельмени/5. Пучок укропа — настроить (выдели модель пучка)"", priority = 204)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPelmeniSetup.cs	[MenuItem(Root + ""6. Плоскогубцы (выдели модель или сделаю простые)"", priority = 205)]	[MenuItem(""CatCooks/Блюда/Основные/Пельмени/6. Плоскогубцы (выдели модель или сделаю простые)"", priority = 205)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPelmeniSetup.cs	[MenuItem(Root + ""3. Проверить (тесто)"", priority = 202)]	[MenuItem(""CatCooks/Блюда/Основные/Пельмени/3. Проверить (тесто)"", priority = 202)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPlovCookingSetup.cs	[MenuItem(""CatCooks/Плов/2а. Настроить казан"", false, 120)]	[MenuItem(""CatCooks/Блюда/Плов/2а. Настроить казан"", false, 120)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPlovCookingSetup.cs	[MenuItem(""CatCooks/Плов/2б. Настроить промывку риса в рюмке"", false, 121)]	[MenuItem(""CatCooks/Блюда/Плов/2б. Настроить промывку риса в рюмке"", false, 121)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPlovPlacement.cs	[MenuItem(""CatCooks/Плов/2в. Поставить казан и крышку"", false, 122)]	[MenuItem(""CatCooks/Блюда/Плов/2в. Поставить казан и крышку"", false, 122)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPlovSupplySetup.cs	[MenuItem(""CatCooks/Плов/1. Продукты и доставка набора Казан"", false, 111)]	[MenuItem(""CatCooks/Блюда/Плов/1. Продукты и доставка набора Казан"", false, 111)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPotDoctor.cs	[MenuItem(""CatCooks/Диагностика кастрюли"", priority = 0)]	[MenuItem(""CatCooks/Диагностика/Проверить кастрюлю"", priority = 0)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPotatoPressSetup.cs	[MenuItem(Menu, true)]	[MenuItem(""CatCooks/Блюда/Фиш энд чипс/5. Картофельная решётка"", true)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPotatoPressSetup.cs	[MenuItem(Menu, false, 50)]	[MenuItem(""CatCooks/Блюда/Фиш энд чипс/5. Картофельная решётка"", false, 50)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPotatoPressSetup.cs	[MenuItem(FinishMenu, true)]	[MenuItem(""CatCooks/Блюда/Фиш энд чипс/6. Картофель фри до подачи"", true)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPotatoPressSetup.cs	[MenuItem(FinishMenu, false, 60)]	[MenuItem(""CatCooks/Блюда/Фиш энд чипс/6. Картофель фри до подачи"", false, 60)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPourSetup.cs	[MenuItem(""CatCooks/Струи/1. Подключить шейдеры"", priority = 1)]	[MenuItem(""CatCooks/Кухня/Струи/1. Подключить шейдеры"", priority = 1)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPourSetup.cs	[MenuItem(""CatCooks/Струи/2. Настроить выделенное (бидон, ведро)"", priority = 2)]	[MenuItem(""CatCooks/Кухня/Струи/2. Настроить выделенное (бидон, ведро)"", priority = 2)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPourSetup.cs	[MenuItem(""CatCooks/Струи/2. Настроить выделенное (бидон, ведро)"", true)]	[MenuItem(""CatCooks/Кухня/Струи/2. Настроить выделенное (бидон, ведро)"", true)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPourSetup.cs	[MenuItem(""CatCooks/Струи/3. Витрина струй в сцене"", priority = 3)]	[MenuItem(""CatCooks/Архив/Струи/3. Витрина струй в сцене"", priority = 3)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksPourSetup.cs	[MenuItem(""CatCooks/Струи/4. Найти старую систему жидкостей (перед удалением)"", priority = 20)]	[MenuItem(""CatCooks/Архив/Струи/4. Найти старую систему жидкостей (перед удалением)"", priority = 20)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksProductCheck.cs	[MenuItem(""CatCooks/Еда/Проверить выделенный продукт"")]	[MenuItem(""CatCooks/Диагностика/Проверить выделенный продукт"")]
Assets/Scripts/NewCookingSystem/Editor/CatCooksProductCleanup.cs	[MenuItem(""CatCooks/Еда/Чистка: неиспользуемые продукты"", priority = 30)]	[MenuItem(""CatCooks/Архив/Массовые изменения/Чистка: неиспользуемые продукты"", priority = 30)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksRecipeSetup.cs	[MenuItem(""CatCooks/Рецепты/Создать базовые рецепты (сливки, масло, сметана, мороженое)"", priority = 1)]	[MenuItem(""CatCooks/Кухня/Рецепты/Создать базовые рецепты (сливки, масло, сметана, мороженое)"", priority = 1)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksRecipeSetup.cs	[MenuItem(""CatCooks/Рецепты/Создать рецепт бульона"", priority = 3)]	[MenuItem(""CatCooks/Кухня/Рецепты/Создать рецепт бульона"", priority = 3)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksRecipeSetup.cs	[MenuItem(""CatCooks/Рецепты/Создать меры (вёдра, мастерки)"", priority = 2)]	[MenuItem(""CatCooks/Кухня/Рецепты/Создать меры (вёдра, мастерки)"", priority = 2)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksRemoveThief.cs	[MenuItem(""CatCooks/Кот-воришка/✖ Удалить кота-воришку совсем (сцена + скрипты + префабы)"", priority = 900)]	[MenuItem(""CatCooks/Архив/Удаление/Кот-воришка/✖ Удалить кота-воришку совсем (сцена + скрипты + префабы)"", priority = 900)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksReshapeCookware.cs	[MenuItem(""CatCooks/Тара/Пропорции: ниже и шире (выдели тару)"", priority = 50)]	[MenuItem(""CatCooks/Кухня/Тара/Пропорции: ниже и шире (выдели тару)"", priority = 50)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksReshapeCookware.cs	[MenuItem(""CatCooks/Тара/Перемерить полость: вода, горка, дно, коллайдеры (выдели кастрюлю)"", priority = 51)]	[MenuItem(""CatCooks/Кухня/Тара/Перемерить полость: вода, горка, дно, коллайдеры (выдели кастрюлю)"", priority = 51)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksSackFix.cs	[MenuItem(""CatCooks/Котлеты/6б. Мешок сухарей: проверить и починить (выдели мешок в сцене или префаб)"", priority = 306)]	[MenuItem(""CatCooks/Блюда/Основные/Котлеты/6б. Мешок сухарей: проверить и починить (выдели мешок в сцене или префаб)"", priority = 306)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksShashlikGrill.cs	[MenuItem(""CatCooks/Шашлык/7. Рама для шампуров на костёр (жарка) и снятие на тарелку"", priority = 347)]	[MenuItem(""CatCooks/Блюда/Гриль/Шашлык/7. Рама для шампуров на костёр (жарка) и снятие на тарелку"", priority = 347)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksShashlikMarinade.cs	[MenuItem(""CatCooks/Шашлык/6. Маринад кусками: продукт «Лук маринованный»"", priority = 346)]	[MenuItem(""CatCooks/Блюда/Гриль/Шашлык/6. Маринад кусками: продукт «Лук маринованный»"", priority = 346)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksShashlikMeat.cs	[MenuItem(""CatCooks/Шашлык/3. Свиная шея: длинный кусок (пересобрать)"", priority = 342)]	[MenuItem(""CatCooks/Блюда/Гриль/Шашлык/3. Свиная шея: длинный кусок (пересобрать)"", priority = 342)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksShashlikMeat.cs	[MenuItem(""CatCooks/Шашлык/Масштаб мяса/×1 (обычный)"", priority = 350)]	[MenuItem(""CatCooks/Блюда/Гриль/Шашлык/Масштаб мяса/×1 (обычный)"", priority = 350)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksShashlikMeat.cs	[MenuItem(""CatCooks/Шашлык/Масштаб мяса/×2"", priority = 351)]	[MenuItem(""CatCooks/Блюда/Гриль/Шашлык/Масштаб мяса/×2"", priority = 351)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksShashlikMeat.cs	[MenuItem(""CatCooks/Шашлык/Масштаб мяса/×3"", priority = 352)]	[MenuItem(""CatCooks/Блюда/Гриль/Шашлык/Масштаб мяса/×3"", priority = 352)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksShashlikMeat.cs	[MenuItem(""CatCooks/Шашлык/Починить сетевые префабы (AssetPathHash)"", priority = 360)]	[MenuItem(""CatCooks/Блюда/Гриль/Шашлык/Починить сетевые префабы (AssetPathHash)"", priority = 360)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksShashlikSetup.cs	[MenuItem(Root + ""1. Продукты, лимон, свиная шея с туши, маринад"", priority = 340)]	[MenuItem(""CatCooks/Блюда/Гриль/Шашлык/1. Продукты, лимон, свиная шея с туши, маринад"", priority = 340)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksShashlikSkewers.cs	[MenuItem(""CatCooks/Шашлык/5. Шампуры-арматура и стойка в сцену (нанизать)"", priority = 344)]	[MenuItem(""CatCooks/Блюда/Гриль/Шашлык/5. Шампуры-арматура и стойка в сцену (нанизать)"", priority = 344)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksShashlikSupply.cs	[MenuItem(""CatCooks/Шашлык/2. Доставка: шея куском свиньи, пресет «Шашлык», ужин дня"", priority = 341)]	[MenuItem(""CatCooks/Блюда/Гриль/Шашлык/2. Доставка: шея куском свиньи, пресет «Шашлык», ужин дня"", priority = 341)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksShashlikSupply.cs	[MenuItem(""CatCooks/Шашлык/4. Проверка: всё ли есть для шашлыка"", priority = 343)]	[MenuItem(""CatCooks/Блюда/Гриль/Шашлык/4. Проверка: всё ли есть для шашлыка"", priority = 343)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksSherbetSetup.cs	[MenuItem(InstallMenu)]	[MenuItem(""CatCooks/Блюда/Шербет/Установить гранат, рецепт и доставку"")]
Assets/Scripts/NewCookingSystem/Editor/CatCooksSherbetSetup.cs	[MenuItem(""CatCooks/Шербет/Добавить шербет к поставке плова"")]	[MenuItem(""CatCooks/Блюда/Шербет/Добавить шербет к поставке плова"")]
Assets/Scripts/NewCookingSystem/Editor/CatCooksSizeAudit.cs	[MenuItem(""CatCooks/Проверка/Размеры и порции еды (отчёт)"")]	[MenuItem(""CatCooks/Диагностика/Размеры и порции еды (отчёт)"")]
Assets/Scripts/NewCookingSystem/Editor/CatCooksSledgeModelSetup.cs	[MenuItem(""CatCooks/Котлеты/8. Кувалда: новая модель (выдели кувалду в сцене; модель sledgehummer.fbx в проекте)"", priority = 307)]	[MenuItem(""CatCooks/Блюда/Основные/Котлеты/8. Кувалда: новая модель (выдели кувалду в сцене; модель sledgehummer.fbx в проекте)"", priority = 307)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksSlicerReadWrite.cs	[MenuItem(""CatCooks/Овощи/Ровный срез: Read/Write моделям слайсеров (лук, лимон…)"", priority = 60)]	[MenuItem(""CatCooks/Кухня/Овощи/Ровный срез: Read-Write моделям слайсеров (лук, лимон…)"", priority = 60)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksStroganoffSetup.cs	[MenuItem(Root + ""1. Продукты и правила (соломка, обжаренная, с луком, бефстроганов)"", priority = 290)]	[MenuItem(""CatCooks/Блюда/Основные/Бефстроганов/1. Продукты и правила (соломка, обжаренная, с луком, бефстроганов)"", priority = 290)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksStroganoffSetup.cs	[MenuItem(Root + ""2. Сковорода — еда кусочками (выдели сковороду)"", priority = 291)]	[MenuItem(""CatCooks/Блюда/Основные/Бефстроганов/2. Сковорода — еда кусочками (выдели сковороду)"", priority = 291)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksStroganoffSetup.cs	[MenuItem(Root + ""3. Тарелка — подача и звёзды (выдели тарелку)"", priority = 292)]	[MenuItem(""CatCooks/Блюда/Основные/Бефстроганов/3. Тарелка — подача и звёзды (выдели тарелку)"", priority = 292)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksStroganoffSetup.cs	[MenuItem(Root + ""4. Проверка"", priority = 293)]	[MenuItem(""CatCooks/Блюда/Основные/Бефстроганов/4. Проверка"", priority = 293)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksSubRecipes.cs	[MenuItem(""CatCooks/Еда/Создать полуфабрикаты и рецепты"", priority = 12)]	[MenuItem(""CatCooks/Архив/Первичная настройка/Создать полуфабрикаты и рецепты"", priority = 12)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksSubRecipes.cs	[MenuItem(""CatCooks/Еда/Проверить рецепты"", priority = 13)]	[MenuItem(""CatCooks/Диагностика/Проверить рецепты"", priority = 13)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksSubstanceSetup.cs	[MenuItem(""CatCooks/Вещества/1. Создать профили и таблицу (масло, какао-порошок)"", priority = 90)]	[MenuItem(""CatCooks/Кухня/Вещества/1. Создать профили и таблицу (масло, какао-порошок)"", priority = 90)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksSubstanceSetup.cs	[MenuItem(""CatCooks/Вещества/2. Проверка (отчёт, префабы не меняются)"", priority = 91)]	[MenuItem(""CatCooks/Диагностика/Проверить вещества"", priority = 91)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksSuissaSetup.cs	[MenuItem(""CatCooks/Лимонада суиса/Установить рецепт и доставку"", false, 111)]	[MenuItem(""CatCooks/Блюда/Лимонада суиса/Установить рецепт и доставку"", false, 111)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksTatinSetup.cs	[MenuItem(""CatCooks/Тарт Татен/1. Яблоки, слайсы и доставка"", false, 10)]	[MenuItem(""CatCooks/Блюда/Тарт Татен/1. Яблоки, слайсы и доставка"", false, 10)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksTatinStages.cs	[MenuItem(""CatCooks/Тарт Татен/2. Карамель и яблочный веер"", false, 20)]	[MenuItem(""CatCooks/Блюда/Тарт Татен/2. Карамель и яблочный веер"", false, 20)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksTatinStages.cs	[MenuItem(""CatCooks/Тарт Татен/3. Замес песочного теста"", false, 30)]	[MenuItem(""CatCooks/Блюда/Тарт Татен/3. Замес песочного теста"", false, 30)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksTatinStages.cs	[MenuItem(""CatCooks/Тарт Татен/4. Каток и укладка"", false, 40)]	[MenuItem(""CatCooks/Блюда/Тарт Татен/4. Каток и укладка"", false, 40)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksTatinStages.cs	[MenuItem(""CatCooks/Тарт Татен/5. Выпечка в открытой сковороде"", false, 50)]	[MenuItem(""CatCooks/Блюда/Тарт Татен/5. Выпечка в открытой сковороде"", false, 50)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksTatinStages.cs	[MenuItem(""CatCooks/Тарт Татен/6. Снятие, нарезка и подача"", false, 60)]	[MenuItem(""CatCooks/Блюда/Тарт Татен/6. Снятие, нарезка и подача"", false, 60)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksThermoProbeSetup.cs	[MenuItem(""CatCooks/Котлеты/9. Термощуп — в сцену (и префаб)"", priority = 308)]	[MenuItem(""CatCooks/Блюда/Основные/Котлеты/9. Термощуп — в сцену (и префаб)"", priority = 308)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksTorchSetup.cs	[MenuItem(""CatCooks/Горелки/1. Настроить выделенное (горелка, кровельная, баллон)"", priority = 80)]	[MenuItem(""CatCooks/Кухня/Оборудование/Горелки/1. Настроить выделенное (горелка, кровельная, баллон)"", priority = 80)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksTorchSetup.cs	[MenuItem(""CatCooks/Горелки/2. Сопло горелки — на другой конец"", priority = 81)]	[MenuItem(""CatCooks/Кухня/Оборудование/Горелки/2. Сопло горелки — на другой конец"", priority = 81)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksVanillaSetup.cs	[MenuItem(""CatCooks/Десерты/8. Ваниль: продукт, новый стручок (одним объектом), мороженое с ванилью"", priority = 120)]	[MenuItem(""CatCooks/Блюда/Выпечка и сладкое/Аляска/8. Ваниль: продукт, новый стручок (одним объектом), мороженое с ванилью"", priority = 120)]
Assets/Scripts/NewCookingSystem/Editor/CatCooksVegetableSetup.cs	[MenuItem(""CatCooks/Овощи/Настроить выделенные"")]	[MenuItem(""CatCooks/Кухня/Овощи/Настроить выделенные"")]
Assets/Scripts/NewCookingSystem/Editor/CatCooksVesselSetup.cs	[MenuItem(""CatCooks/Еда/Создать тары"", priority = 14)]	[MenuItem(""CatCooks/Архив/Первичная настройка/Создать тары"", priority = 14)]
Assets/Scripts/NewCookingSystem/Editor/FiloAssemblySetup.cs	[MenuItem(""CatCooks/Пахлава/2. Лист, форма, начинка и ромбы"")]	[MenuItem(""CatCooks/Архив/Разовые установки/Пахлава/2. Лист, форма, начинка и ромбы"")]
Assets/Scripts/NewCookingSystem/Editor/FiloEggInstall.cs	[MenuItem(""CatCooks/Пахлава/1.2. Фило — яйца и визуал"")]	[MenuItem(""CatCooks/Архив/Разовые установки/Пахлава/1.2. Фило — яйца и визуал"")]
Assets/Scripts/NewCookingSystem/Editor/FiloFinishSetup.cs	[MenuItem(""CatCooks/Пахлава/3. Выпечка, сироп и сервировка"")]	[MenuItem(""CatCooks/Архив/Разовые установки/Пахлава/3. Выпечка, сироп и сервировка"")]
Assets/Scripts/NewCookingSystem/Editor/FiloHandSetup.cs	[MenuItem(""CatCooks/Пахлава/1.3. Фило в руки и раскатка"")]	[MenuItem(""CatCooks/Архив/Разовые установки/Пахлава/1.3. Фило в руки и раскатка"")]
Assets/Scripts/NewCookingSystem/Editor/FiloTestReport.cs	[MenuItem(""CatCooks/Пахлава/4. ZIP для разбора ошибок"")]	[MenuItem(""CatCooks/Диагностика/Пахлава — ZIP для разбора ошибок"")]
Assets/Scripts/NewCookingSystem/Editor/FiloTrayInstall.cs	[MenuItem(""CatCooks/Пахлава/1.1. Замес в корыте и подсказки"")]	[MenuItem(""CatCooks/Архив/Разовые установки/Пахлава/1.1. Замес в корыте и подсказки"")]
Assets/Scripts/NewCookingSystem/Editor/MilkBucket248Setup.cs	[MenuItem(""CatCooks/Молоко/1. Исправить наливание в ведро"")]	[MenuItem(""CatCooks/Архив/Разовые установки/Молоко/1. Исправить наливание в ведро"")]
Assets/Scripts/NewCookingSystem/Editor/SherbetDeliverySetup.cs	[MenuItem(""CatCooks/Шербет/Привезти плов и шербет сейчас"")]	[MenuItem(""CatCooks/Блюда/Шербет/Привезти плов и шербет сейчас"")]
Assets/Scripts/NewCookingSystem/Supply/Editor/CatCooksCranberrySetup.cs	[MenuItem(""CatCooks/Доставка/5. Клюква: модель, префаб, в базу и каталог"", priority = 5)]	[MenuItem(""CatCooks/Кухня/Доставка/5. Клюква: модель, префаб, в базу и каталог"", priority = 5)]
Assets/Scripts/NewCookingSystem/Supply/Editor/CatCooksEggTraySetup.cs	[MenuItem(""CatCooks/Доставка/5б. Ящик для яиц (48 шт., полный размер) из префаба яйца"", priority = 5)]	[MenuItem(""CatCooks/Кухня/Доставка/5б. Ящик для яиц (48 шт., полный размер) из префаба яйца"", priority = 5)]
Assets/Scripts/NewCookingSystem/Supply/Editor/CatCooksSupplySetup.cs	[MenuItem(""CatCooks/Доставка/1. Ящик и площадка (модели и префабы)"", priority = 1)]	[MenuItem(""CatCooks/Кухня/Доставка/1. Ящик и площадка (модели и префабы)"", priority = 1)]
Assets/Scripts/NewCookingSystem/Supply/Editor/CatCooksSupplySetup.cs	[MenuItem(""CatCooks/Доставка/2. Выделенное в сцене → в папку базовых префабов"", priority = 2)]	[MenuItem(""CatCooks/Кухня/Доставка/2. Выделенное в сцене → в папку базовых префабов"", priority = 2)]
Assets/Scripts/NewCookingSystem/Supply/Editor/CatCooksSupplySetup.cs	[MenuItem(""CatCooks/Доставка/3. Каталог из папки базовых префабов (+ латиница)"", priority = 3)]	[MenuItem(""CatCooks/Кухня/Доставка/3. Каталог из папки базовых префабов (+ латиница)"", priority = 3)]
Assets/Scripts/NewCookingSystem/Supply/Editor/CatCooksSupplySetup.cs	[MenuItem(""CatCooks/Доставка/4. Поставить доставку в сцену"", priority = 4)]	[MenuItem(""CatCooks/Кухня/Доставка/4. Поставить доставку в сцену"", priority = 4)]
Assets/Scripts/NewCookingSystem/Supply/Editor/CatCooksSupplySetup.cs	[MenuItem(""CatCooks/Доставка/6. Ужин дня: котлеты с пюре · Аляска · морс"", priority = 6)]	[MenuItem(""CatCooks/Кухня/Доставка/6. Ужин дня: котлеты с пюре · Аляска · морс"", priority = 6)]
Assets/Scripts/NewCookingSystem/Supply/Editor/CatCooksSupplySetup.cs	[MenuItem(""CatCooks/Доставка/7. Проверка: ящики, каталог, ужин дня"", priority = 20)]	[MenuItem(""CatCooks/Диагностика/Проверить ящики, каталог и ужин"", priority = 20)]
Assets/Scripts/UI/Editor/UiSceneBuilder.cs	[MenuItem(MenuBuild, false, 0)]	[MenuItem(""CatCooks/Игра/Интерфейс/Собрать UI в сцене %#u"", false, 0)]
Assets/Scripts/UI/Editor/UiSceneBuilder.cs	[MenuItem(MenuClear, false, 1)]	[MenuItem(""CatCooks/Игра/Интерфейс/Удалить превью"", false, 1)]
Assets/Scripts/UI/Editor/UiSceneBuilder.cs	[MenuItem(MenuRead, false, 2)]	[MenuItem(""CatCooks/Игра/Интерфейс/Считать правки обратно"", false, 2)]
Assets/Scripts/UI/Editor/UiSceneBuilder.cs	[MenuItem(MenuMain, false, 20)]	[MenuItem(""CatCooks/Игра/Интерфейс/Показать: главный поднос"", false, 20)]
Assets/Scripts/UI/Editor/UiSceneBuilder.cs	[MenuItem(MenuSettings, false, 21)]	[MenuItem(""CatCooks/Игра/Интерфейс/Показать: настройки"", false, 21)]
Assets/Scripts/UI/Editor/UiSceneBuilder.cs	[MenuItem(MenuInterface, false, 22)]	[MenuItem(""CatCooks/Игра/Интерфейс/Показать: размеры"", false, 22)]
Assets/Scripts/VehicleWorkshop/Editor/CCBucketScoopSetup.cs	[MenuItem(""CatCooks/Техника/Ковши черпают пюре и фарш (экскаваторы, бульдозер)"")]	[MenuItem(""CatCooks/Техника/Ковши/Ковши черпают пюре и фарш (экскаваторы, бульдозер)"")]
Assets/Scripts/VehicleWorkshop/Editor/CCBulldozerCleanRigSetup.cs	[MenuItem(""CatCooks/Vehicle Workshop/02F Create clean bulldozer"")]	[MenuItem(""CatCooks/Техника/Бульдозер/02F Create clean bulldozer"")]
Assets/Scripts/VehicleWorkshop/Editor/CCBulldozerCompactSetup.cs	[MenuItem(""CatCooks/Vehicle Workshop/02B Fit compact bulldozer bucket"")]	[MenuItem(""CatCooks/Техника/Бульдозер/02B Fit compact bulldozer bucket"")]
Assets/Scripts/VehicleWorkshop/Editor/CCBulldozerDriveCheckSetup.cs	[MenuItem(""CatCooks/Vehicle Workshop/02G Check and tune bulldozer drive"")]	[MenuItem(""CatCooks/Техника/Бульдозер/02G Check and tune bulldozer drive"")]
Assets/Scripts/VehicleWorkshop/Editor/CCBulldozerDriveSetup.cs	[MenuItem(""CatCooks/Vehicle Workshop/02C Set up bulldozer drive and blade"")]	[MenuItem(""CatCooks/Техника/Бульдозер/02C Set up bulldozer drive and blade"")]
Assets/Scripts/VehicleWorkshop/Editor/CCBulldozerSetup.cs	[MenuItem(""CatCooks/Vehicle Workshop/02 Fit deep bulldozer bucket"")]	[MenuItem(""CatCooks/Техника/Бульдозер/02 Fit deep bulldozer bucket"")]
Assets/Scripts/VehicleWorkshop/Editor/CCBulldozerTrackAlignment.cs	[MenuItem(""CatCooks/Vehicle Workshop/02E Align bulldozer belts to chassis"")]	[MenuItem(""CatCooks/Техника/Бульдозер/02E Align bulldozer belts to chassis"")]
Assets/Scripts/VehicleWorkshop/Editor/CCBulldozerTrackRepair.cs	[MenuItem(""CatCooks/Vehicle Workshop/02D Repair bulldozer tracks and suspension"")]	[MenuItem(""CatCooks/Техника/Бульдозер/02D Repair bulldozer tracks and suspension"")]
Assets/Scripts/VehicleWorkshop/Editor/CCConcreteTruckRearSetup.cs	[MenuItem(""CatCooks/Vehicle Workshop/03C Set up mixer levers and chute"")]	[MenuItem(""CatCooks/Техника/Бетоновоз/03C Set up mixer levers and chute"")]
Assets/Scripts/VehicleWorkshop/Editor/CCConcreteTruckSetup.cs	[MenuItem(""CatCooks/Vehicle Workshop/03 Create corrected concrete truck"")]	[MenuItem(""CatCooks/Техника/Бетоновоз/03 Create corrected concrete truck"")]
Assets/Scripts/VehicleWorkshop/Editor/CCConcreteTruckSetup.cs	[MenuItem(""CatCooks/Vehicle Workshop/03 Repair selected concrete drum pivot"")]	[MenuItem(""CatCooks/Техника/Бетоновоз/03 Repair selected concrete drum pivot"")]
Assets/Scripts/VehicleWorkshop/Editor/CCConcreteTruckSetup.cs	[MenuItem(""CatCooks/Vehicle Workshop/03A Replace selected concrete drum only"")]	[MenuItem(""CatCooks/Техника/Бетоновоз/03A Replace selected concrete drum only"")]
Assets/Scripts/VehicleWorkshop/Editor/CCDumpTruckCleanSetup.cs	[MenuItem(""CatCooks/Vehicle Workshop/04E Create clean dump truck"")]	[MenuItem(""CatCooks/Техника/Самосвал/04E Create clean dump truck"")]
Assets/Scripts/VehicleWorkshop/Editor/CCDumpTruckFeedbackSetup.cs	[MenuItem(""CatCooks/Vehicle Workshop/04D Rebuild dump truck wheels at stock scale"")]	[MenuItem(""CatCooks/Техника/Самосвал/04D Rebuild dump truck wheels at stock scale"")]
Assets/Scripts/VehicleWorkshop/Editor/CCDumpTruckRideSetup.cs	[MenuItem(""CatCooks/Vehicle Workshop/04A Repair dump truck ride and tailgate"")]	[MenuItem(""CatCooks/Техника/Самосвал/04A Repair dump truck ride and tailgate"")]
Assets/Scripts/VehicleWorkshop/Editor/CCDumpTruckSetup.cs	[MenuItem(""CatCooks/Vehicle Workshop/04 Create dump truck"")]	[MenuItem(""CatCooks/Техника/Самосвал/04 Create dump truck"")]
Assets/Scripts/VehicleWorkshop/Editor/CCDumpTruckSetup.cs	[MenuItem(""CatCooks/Vehicle Workshop/04 Adapt selected dump truck"")]	[MenuItem(""CatCooks/Техника/Самосвал/04 Adapt selected dump truck"")]
Assets/Scripts/VehicleWorkshop/Editor/CCExcavatorSetup.cs	[MenuItem(""CatCooks/Vehicle Workshop/01 Repair selected excavator"")]	[MenuItem(""CatCooks/Техника/Экскаватор/01 Repair selected excavator"")]
Assets/Scripts/VehicleWorkshop/Editor/CCLargeExcavatorUpdate.cs	[MenuItem(""CatCooks/Vehicle Workshop/01B Tune large excavator and align bucket piston"")]	[MenuItem(""CatCooks/Техника/Экскаватор/01B Tune large excavator and align bucket piston"")]
Assets/Scripts/VehicleWorkshop/Editor/CCMiniExcavatorBig.cs	[MenuItem(""CatCooks/Vehicle Workshop/06b Мини-экскаватор: увеличить ×2 + дисковая пила (горизонтальная)"")]	[MenuItem(""CatCooks/Техника/Мини-экскаватор/06b Мини-экскаватор: увеличить ×2 + дисковая пила (горизонтальная)"")]
Assets/Scripts/VehicleWorkshop/Editor/CCMiniExcavatorSetup.cs	[MenuItem(""CatCooks/Vehicle Workshop/06 Create mini excavator"")]	[MenuItem(""CatCooks/Техника/Мини-экскаватор/06 Create mini excavator"")]
Assets/Scripts/VehicleWorkshop/Editor/CCMobileCraneRigSetup.cs	[MenuItem(Menu)]	[MenuItem(""CatCooks/Техника/Автокран/09 Собрать автокран на месте выбранного"")]
Assets/Scripts/VehicleWorkshop/Editor/CCMobileCraneRigSetup.cs	[MenuItem(""CatCooks/Vehicle Workshop/09B Обновить рычаги и телескоп выбранного крана"")]	[MenuItem(""CatCooks/Техника/Автокран/09B Обновить рычаги и телескоп выбранного крана"")]
Assets/Scripts/VehicleWorkshop/Editor/CCMobileCraneWinchSetup.cs	[MenuItem(Menu)]	[MenuItem(""CatCooks/Техника/Автокран/09C Установить крюк и лебёдку"")]
Assets/Scripts/VehicleWorkshop/Editor/CCMobileHookSlingSetup.cs	[MenuItem(Menu + ""09D Физический крюк и стропы в сцене"")]	[MenuItem(""CatCooks/Техника/Автокран/09D Физический крюк и стропы в сцене"")]
Assets/Scripts/VehicleWorkshop/Editor/CCMobileHookSlingSetup.cs	[MenuItem(Menu + ""09D Подготовить выбранную тушу"")]	[MenuItem(""CatCooks/Техника/Автокран/09D Подготовить выбранную тушу"")]
Assets/Scripts/VehicleWorkshop/Editor/CCScissorLiftConsoleSetup.cs	[MenuItem(""CatCooks/Vehicle Workshop/05A Set up standing lift controls"")]	[MenuItem(""CatCooks/Техника/Подъёмник/05A Set up standing lift controls"")]
Assets/Scripts/VehicleWorkshop/Editor/CCScissorLiftSetup.cs	[MenuItem(""CatCooks/Vehicle Workshop/05 Create scissor lift"")]	[MenuItem(""CatCooks/Техника/Подъёмник/05 Create scissor lift"")]
Assets/Scripts/instruments/Ladle/Editor/CatCooksLadleSetup.cs	[MenuItem(""CatCooks/Инструменты/Ведро-черпак в сцену"")]	[MenuItem(""CatCooks/Кухня/Оборудование/Инструменты/Ведро-черпак в сцену"")]
Assets/Scripts/instruments/Technica/KranBash/Editor/CCTowerCraneSetup.cs	[MenuItem(""CatCooks/Техника/Башенный кран: собрать из модели"", priority = 40)]	[MenuItem(""CatCooks/Техника/Башенный кран/Башенный кран: собрать из модели"", priority = 40)]
Assets/Scripts/instruments/Technica/KranBash/Editor/CCTowerCraneSetup.cs	[MenuItem(""CatCooks/Техника/Башенный кран: починить сетевые id"", priority = 41)]	[MenuItem(""CatCooks/Техника/Башенный кран/Башенный кран: починить сетевые id"", priority = 41)]
Assets/Scripts/partical/CatCooksDebrisSetup.cs	[MenuItem(""CatCooks/Ошмётки/Создать профиль: картошка"", priority = 200)]	[MenuItem(""CatCooks/Игра/Ошмётки/Создать профиль: картошка"", priority = 200)]
Assets/Scripts/partical/CatCooksDebrisSetup.cs	[MenuItem(""CatCooks/Ошмётки/Где что настраивается"", priority = 201)]	[MenuItem(""CatCooks/Игра/Ошмётки/Где что настраивается"", priority = 201)]";
    }
}
