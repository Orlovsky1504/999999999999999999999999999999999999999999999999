using System;
using System.Collections.Generic;
using System.Reflection;
using Logger = LabApi.Features.Console.Logger;

namespace ExplosiveBelt
{
    /// <summary>
    /// Автоматически добавляет схематик пояса в исключения standalone MEROptimizer.
    /// Без этого MEROptimizer уничтожает примитивы схематика на сервере и шлёт
    /// клиентам статические клон-снимки — пояс виден в позе спавна и не двигается,
    /// хотя сервер синхронизирует его исправно.
    /// excludedNames — живой список, проверяемый при КАЖДОМ спавне схематика
    /// (OnSchematicSpawned: ev.Schematic.Name.Contains(...)), поэтому добавление
    /// в него на лету действует сразу для последующих спавнов. Вся карта при
    /// этом остаётся оптимизированной — исключается только пояс (17 примитивов).
    /// </summary>
    internal static class MeroGuard
    {
        private static bool _logged;

        /// <summary>Гарантировать, что имя схематика есть в exclude-списке MEROptimizer. Безопасно вызывать каждый раз.</summary>
        public static void EnsureExcluded(string schematicName)
        {
            if (string.IsNullOrEmpty(schematicName))
                return;

            try
            {
                Assembly asm = null;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (a.GetName().Name == "MEROptimizer")
                    {
                        asm = a;
                        break;
                    }
                }

                if (asm == null)
                    return; // MEROptimizer не установлен — исключения не требуются

                Type pluginType = asm.GetType("MEROptimizer.Plugin");
                FieldInfo appField = pluginType != null
                    ? pluginType.GetField("merOptimizer", BindingFlags.Public | BindingFlags.Static)
                    : null;
                object app = appField != null ? appField.GetValue(null) : null;
                if (app == null)
                    return; // MEROptimizer ещё не включён — добавим при следующем спавне

                FieldInfo listField = app.GetType().GetField(
                    "excludedNames", BindingFlags.NonPublic | BindingFlags.Instance);
                if (listField != null && listField.GetValue(app) is List<string> list)
                {
                    if (!list.Contains(schematicName))
                    {
                        list.Add(schematicName);
                        if (!_logged)
                        {
                            _logged = true;
                            Logger.Info("[ExplosiveBelt] MEROptimizer: '" + schematicName
                                + "' добавлен в исключения — пояс не оптимизируется, карта остаётся на оптимайзере.");
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Logger.Warn("[ExplosiveBelt] MeroGuard: " + e.Message);
            }
        }
    }
}
