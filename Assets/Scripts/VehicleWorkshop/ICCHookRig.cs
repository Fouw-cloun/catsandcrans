using FishNet.Object;
using UnityEngine;

/// <summary>
/// v96. Кран, на тросе которого висит физический крюк (CraneHook) с ручным наведением и стропами (CCMobileHookGuide).
/// Автокран работает через свои поля лебёдки (CCMobileCraneWinch / CraneOperatorSeat / CraneState),
/// башенный кран (CCTowerCrane) — через этот интерфейс: Hook Guide → Rig Source.
/// </summary>
public interface ICCHookRig
{
    /// <summary>Откуда выходит трос (блок каретки / оголовок стрелы).</summary>
    Transform RopeTop { get; }
    /// <summary>Длина троса сейчас, м.</summary>
    float RopeLength { get; }
    /// <summary>Куда смотрит стрела (по горизонтали) — так поворачивается крюк.</summary>
    Vector3 BoomForward { get; }
    /// <summary>Можно работать с крюком (у автокрана — опоры опущены, у башенного — всегда).</summary>
    bool HookReady { get; }
    /// <summary>Этот игрок (локально) сидит за пультом крана.</summary>
    bool LocalOperator { get; }
    bool IsOperator(NetworkObject player);
    /// <summary>Корень крана: его коллайдеры крюк не задевает.</summary>
    Transform RigRoot { get; }
}
