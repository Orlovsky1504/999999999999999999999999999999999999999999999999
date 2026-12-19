using System;
using LabApi.Events.CustomHandlers;
using LabApi.Features;
using LabApi.Features.Console;
using LabApi.Loader.Features.Plugins;

namespace ExplosiveBelt
{
    /// <summary>
    /// Серверный плагин «Пояс-самоделка» для SCP: Secret Laboratory 14.2.9.
    /// Клиентские моды не требуются: предмет, команды .belt/.det и визуальный
    /// схематик ProjectMER работают целиком на сервере.
    /// </summary>
    public class ExplosiveBeltPlugin : Plugin
    {
        public override string Name => "Explosive Belt";

        public override string Description => "Пояс-самоделка: .belt надеть/снять, .det подрыв, "
            + "срабатывание при смерти носителя (SCP:SL 14.2.9 + LabAPI + ProjectMER схематик).";

        public override string Author => "ExplosiveBelt project";

        // Явная минимальная версия LabAPI (не ссылаемся на LabApiProperties.CompiledVersion:
        // в разных сборках LabAPI это поле то static readonly, то const — жёсткая ссылка
        // падает с MissingFieldException на другой версии LabAPI).
        public override Version RequiredApiVersion => new Version(1, 1, 7);

        private BeltEventHandler _eventHandler;
        private UnityEngine.GameObject _followerGo;

        public override void Enable()
        {
            _eventHandler = new BeltEventHandler();
            CustomHandlersManager.RegisterEventsHandler(_eventHandler);

            BeltManager.Initialize();

            // Раннер покадрового следования поясов за носителями.
            _followerGo = new UnityEngine.GameObject("ExplosiveBeltFollower");
            UnityEngine.Object.DontDestroyOnLoad(_followerGo);
            _followerGo.AddComponent<BeltFollower>();

            // Версия в логе — чтобы сразу видеть, какая DLL реально загружена.
            Version ver = GetType().Assembly.GetName().Version;
            Logger.Info("[ExplosiveBelt] Включён (v" + ver + "). Команды: .belt (надеть/снять), .det (подрыв). "
                + "Схематик: '" + BeltManager.SchematicName + "'.");
        }

        public override void Disable()
        {
            // Снимаем все визуальные объекты и сетевые сущности, отписываемся от событий.
            BeltManager.ClearAll("плагин выключается");
            MerBridge.Reset();

            if (_followerGo != null)
            {
                UnityEngine.Object.Destroy(_followerGo);
                _followerGo = null;
            }

            if (_eventHandler != null)
            {
                CustomHandlersManager.UnregisterEventsHandler(_eventHandler);
                _eventHandler = null;
            }

            Logger.Info("[ExplosiveBelt] Выключен.");
        }
    }
}
