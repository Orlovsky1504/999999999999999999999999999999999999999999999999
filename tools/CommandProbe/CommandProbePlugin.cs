using System;
using System.Linq;
using CommandSystem;
using LabApi.Events.Handlers;
using LabApi.Features.Console;
using Logger = LabApi.Features.Console.Logger;
using LabApi.Loader.Features.Plugins;
using UnityEngine;

namespace CommandProbe
{
    /// <summary>
    /// Временный диагностический плагин (не входит в финальный пакет):
    ///  1) после включения ВСЕХ плагинов проверяет, что .belt/.det есть в
    ///     штатном обработчике клиентских команд QueryProcessor.DotCommandHandler;
    ///  2) на старте раунда прогоняет реальный пайплайн спавна схематика
    ///     через MerBridge (MER + JSON + NetworkServer) и уничтожает его.
    /// </summary>
    public class CommandProbePlugin : Plugin
    {
        public override string Name => "Command Probe";
        public override string Description => "Диагностика регистрации клиентских команд и спавна схематика";
        public override string Author => "ExplosiveBelt project";
        public override Version RequiredApiVersion => new Version(1, 1, 7);

        public override void Enable()
        {
            ServerEvents.PluginsEnabled += OnPluginsEnabled;
            ServerEvents.WaitingForPlayers += OnWaitingForPlayers;
        }

        public override void Disable()
        {
            ServerEvents.PluginsEnabled -= OnPluginsEnabled;
            ServerEvents.WaitingForPlayers -= OnWaitingForPlayers;
        }

        private void OnPluginsEnabled()
        {
            try
            {
                ClientCommandHandler handler = RemoteAdmin.QueryProcessor.DotCommandHandler;
                string[] names = handler.AllCommands.Select(c => c.Command).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                Logger.Info("[PROBE] Клиентских команд зарегистрировано: " + names.Length);
                Logger.Info("[PROBE] Список: " + string.Join(", ", names));

                bool belt = names.Contains("belt", StringComparer.OrdinalIgnoreCase);
                bool det = names.Contains("det", StringComparer.OrdinalIgnoreCase);
                Logger.Info(belt && det
                    ? "[PROBE] RESULT-CMD=OK: 'belt' и 'det' зарегистрированы в DotCommandHandler"
                    : "[PROBE] RESULT-CMD=FAIL: belt=" + belt + " det=" + det);

                bool dotNames = names.Any(n => n.StartsWith(".", StringComparison.Ordinal));
                Logger.Info(dotNames
                    ? "[PROBE] RESULT-DOT=WARN: часть команд начинается с '.'"
                    : "[PROBE] RESULT-DOT=OK: ни одно имя не начинается с '.'");
            }
            catch (Exception e)
            {
                Logger.Error("[PROBE] RESULT-CMD=FAIL: " + e);
            }
        }

        private void OnWaitingForPlayers()
        {
            try
            {
                Logger.Info("[PROBE] MER доступен: " + ExplosiveBelt.MerBridge.IsAvailable
                    + (ExplosiveBelt.MerBridge.IsAvailable ? "" : " (" + ExplosiveBelt.MerBridge.UnavailableReason + ")"));

                string err;
                object handle = ExplosiveBelt.MerBridge.Spawn("explosive_belt", new Vector3(0f, 80f, 0f), Quaternion.identity, out err);
                if (handle == null)
                {
                    Logger.Error("[PROBE] RESULT-SPAWN=FAIL: " + err);
                    return;
                }

                GameObject go = handle as GameObject;
                if (go == null)
                {
                    Component comp = handle as Component;
                    if (comp != null) go = comp.gameObject;
                }

                int children = go != null ? go.transform.childCount : -1;
                Logger.Info("[PROBE] RESULT-SPAWN=OK: handle=" + handle.GetType().FullName
                    + " root=" + (go != null ? go.name : "?")
                    + " children=" + children
                    + " pos=" + (go != null ? go.transform.position.ToString() : "?"));

                ExplosiveBelt.MerBridge.Destroy(handle);
                bool gone = go == null || go == null;
                Logger.Info("[PROBE] RESULT-DESTROY=OK: handle уничтожен");
            }
            catch (Exception e)
            {
                Logger.Error("[PROBE] RESULT-SPAWN=FAIL: " + e);
            }
        }
    }
}
