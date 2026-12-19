using System;
using System.Linq;
using System.Reflection;
using LabApi.Features.Console;
using UnityEngine;
using Logger = LabApi.Features.Console.Logger;

namespace ExplosiveBelt
{
    /// <summary>
    /// Мост к ProjectMER (MapEditorReborn) через рефлексию.
    /// Прямая ссылка на сборку MER НЕ используется намеренно:
    ///  - плагин загружается даже ProjectMER не установлен (graceful degradation);
    ///  - работает с разными именами сборок (MER / ProjectMER / MapEditorReborn)
    ///    и с разными версиями API спавна схематиков.
    /// Все вызовы MER выполняются только после успешного TryResolve().
    /// </summary>
    public static class MerBridge
    {
        private const string ObjectSpawnerTypeName = "MER.Features.ObjectSpawner";
        private static readonly string[] CandidateAssemblyNames = { "MER", "ProjectMER", "MapEditorReborn" };

        private static bool _resolveAttempted;
        private static MethodInfo _spawnMethod;   // ObjectSpawner.SpawnSchematic(string, ...)
        private static MethodInfo _spawnWithOptionsMethod; // SpawnSchematic(SerializableSchematic, SchematicSpawnOptions)
        private static MethodInfo _destroyMethod; // SchematicObject.Destroy()
        private static Type _schematicType;
        private static Type _serializableSchematicType;
        private static Type _spawnOptionsType;

        /// <summary>Причина недоступности (для сообщений игроку/логу), либо null.</summary>
        public static string UnavailableReason { get; private set; }

        public static bool IsAvailable
        {
            get
            {
                TryResolve();
                return _spawnMethod != null;
            }
        }

        /// <summary>
        /// Один раз на процесс находит тип ObjectSpawner и методы спавна/уничтожения.
        /// Не содержит прямых ссылок на типы MER (безопасно при отсутствии сборки).
        /// </summary>
        public static bool TryResolve()
        {
            if (_resolveAttempted)
                return _spawnMethod != null;

            _resolveAttempted = true;
            try
            {
                Type spawner = FindType();

                if (spawner == null)
                {
                    UnavailableReason = "ProjectMER (MapEditorReborn) не установлен или не загружен: тип "
                        + ObjectSpawnerTypeName + " не найден среди загруженных сборок.";
                    return false;
                }

                _spawnMethod = PickSpawnMethod(spawner);
                if (_spawnMethod == null)
                {
                    UnavailableReason = "ProjectMER найден, но метод ObjectSpawner.SpawnSchematic(string, ...) отсутствует "
                        + "(несовместимая версия MER).";
                    return false;
                }

                _schematicType = _spawnMethod.ReturnType;
                _destroyMethod = _schematicType != null
                    ? _schematicType.GetMethod("Destroy", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null)
                    : null;

                // Опционально: перегрузка со SchematicSpawnOptions — нужна, чтобы передать
                // OptimizePrimitives=false (официальная ручка MER для ДВИЖУЮЩИХСЯ схематиков:
                // без неё бэкенд MEROptimizer может усыпить блоки пояса).
                try
                {
                    Assembly projAsm = spawner.Assembly;
                    _serializableSchematicType = projAsm.GetType(
                        "ProjectMER.Features.Serializable.Schematics.SerializableSchematic", false);
                    _spawnOptionsType = projAsm.GetType("ProjectMER.Features.SchematicSpawnOptions", false);
                    if (_serializableSchematicType != null && _spawnOptionsType != null)
                    {
                        _spawnWithOptionsMethod = spawner
                            .GetMethods(BindingFlags.Public | BindingFlags.Static)
                            .FirstOrDefault(m => m.Name == "SpawnSchematic"
                                && m.GetParameters().Length == 2
                                && m.GetParameters()[0].ParameterType == _serializableSchematicType
                                && m.GetParameters()[1].ParameterType == _spawnOptionsType);
                    }
                }
                catch
                {
                    _spawnWithOptionsMethod = null;
                }

                UnavailableReason = null;
                Logger.Info($"[ExplosiveBelt] ProjectMER подключён: {spawner.Assembly.GetName().Name} "
                    + $"({spawner.Assembly.GetName().Version}), метод {_spawnMethod.Name}("
                    + string.Join(", ", _spawnMethod.GetParameters().Select(p => p.ParameterType.Name)) + ").");
                return true;
            }
            catch (Exception e)
            {
                UnavailableReason = "Ошибка инициализации моста к ProjectMER: " + e.Message;
                Logger.Error("[ExplosiveBelt] " + e);
                return false;
            }
        }

        private static Type FindType()
        {
            // 1) По имени сборки (Type.GetType не требует предварительной загрузки).
            foreach (string asmName in CandidateAssemblyNames)
            {
                Type t = Type.GetType(ObjectSpawnerTypeName + ", " + asmName, false);
                if (t != null)
                    return t;
            }

            // 2) Среди уже загруженных сборок (LabAPI загружает плагины до Enable).
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    Type t = asm.GetType(ObjectSpawnerTypeName, false);
                    if (t != null)
                        return t;
                }
                catch
                {
                    // Некоторые динамические сборки могут бросить исключение — пропускаем.
                }
            }

            // 3) Фолбэк: любой загруженный статический класс *ObjectSpawner с SpawnSchematic(string, ...).
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    Type[] types;
                    try
                    {
                        types = asm.GetTypes();
                    }
                    catch (ReflectionTypeLoadException e)
                    {
                        types = e.Types.Where(x => x != null).ToArray();
                    }

                    Type candidate = types.FirstOrDefault(t =>
                        t != null && t.IsAbstract && t.IsSealed // static class
                        && t.Name == "ObjectSpawner"
                        && t.GetMethods(BindingFlags.Public | BindingFlags.Static)
                            .Any(m => m.Name == "SpawnSchematic"
                                && m.GetParameters().Length >= 1
                                && m.GetParameters()[0].ParameterType == typeof(string)));

                    if (candidate != null)
                        return candidate;
                }
                catch
                {
                    // Не даём одной «битой» сборке сломать поиск.
                }
            }

            return null;
        }

        private static MethodInfo PickSpawnMethod(Type spawner)
        {
            // Приоритет: (string, Vector3, Quaternion) -> (string, Vector3, Quaternion, Vector3)
            //            -> (string, Vector3, Vector3) -> (string, Vector3)
            MethodInfo[] candidates = spawner
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == "SpawnSchematic" && !m.IsGenericMethodDefinition)
                .ToArray();

            MethodInfo best = null;
            int bestScore = -1;
            foreach (MethodInfo m in candidates)
            {
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length < 2 || ps.Length > 4 || ps[0].ParameterType != typeof(string)
                    || ps[1].ParameterType != typeof(Vector3))
                    continue;

                int score = ps.Length switch
                {
                    3 when ps[2].ParameterType == typeof(Quaternion) => 100,
                    4 when ps[2].ParameterType == typeof(Quaternion) && ps[3].ParameterType == typeof(Vector3) => 90,
                    3 when ps[2].ParameterType == typeof(Vector3) => 80,
                    2 => 50,
                    _ => -1,
                };

                if (score > bestScore)
                {
                    bestScore = score;
                    best = m;
                }
            }

            return best;
        }

        /// <summary>Сброс кэша (вызывается при выключении плагина).</summary>
        public static void Reset()
        {
            _resolveAttempted = false;
            _spawnMethod = null;
            _spawnWithOptionsMethod = null;
            _destroyMethod = null;
            _schematicType = null;
            _serializableSchematicType = null;
            _spawnOptionsType = null;
            UnavailableReason = null;
        }

        /// <summary>
        /// Спавн схематика пояса. Возвращает null при ошибке (поэтому граната не расходуется).
        /// </summary>
        public static object Spawn(string schematicName, Vector3 position, Quaternion rotation, out string error)
        {
            error = null;
            if (!TryResolve())
            {
                error = UnavailableReason ?? "ProjectMER недоступен.";
                return null;
            }

            try
            {
                object result = SpawnWithOptions(schematicName, position, rotation);

                if (result == null)
                {
                    error = "ProjectMER не смог создать схематик '" + schematicName + "': файл не найден в папке "
                        + "Schematics, неверный формат или событие спавна было отменено. "
                        + "Проверьте, что папка " + schematicName + " лежит в Schematics вашего ProjectMER.";
                }

                return result;
            }
            catch (TargetInvocationException tie)
            {
                Exception inner = tie.InnerException ?? tie;
                error = "Исключение ProjectMER при создании схематика: " + inner.Message;
                Logger.Error("[ExplosiveBelt] SpawnSchematic failed: " + inner);
                return null;
            }
            catch (Exception e)
            {
                error = "Ошибка вызова ProjectMER: " + e.Message;
                Logger.Error("[ExplosiveBelt] SpawnSchematic invoke failed: " + e);
                return null;
            }
        }

        /// <summary>
        /// Спавн через SpawnSchematic(SerializableSchematic, SchematicSpawnOptions) с
        /// OptimizePrimitives=false — MER сам рекомендует этот флаг для движущихся
        /// схематиков (иначе оптимизатор может усыпить блоки: клиент увидит их на
        /// спавн-позе и больше не обновит). Любая ошибка рефлексии → тихий фолбэк
        /// на строковую перегрузку.
        /// </summary>
        private static object SpawnWithOptions(string schematicName, Vector3 position, Quaternion rotation)
        {
            if (_spawnWithOptionsMethod != null && _serializableSchematicType != null && _spawnOptionsType != null)
            {
                try
                {
                    object serializable = Activator.CreateInstance(_serializableSchematicType);
                    SetProp(serializable, "SchematicName", schematicName);
                    SetProp(serializable, "Position", position);
                    SetProp(serializable, "Rotation", rotation.eulerAngles);
                    SetProp(serializable, "Scale", Vector3.one);

                    object options = Activator.CreateInstance(_spawnOptionsType);
                    SetProp(options, "OptimizePrimitives", false);

                    object result = _spawnWithOptionsMethod.Invoke(null, new[] { serializable, options });
                    if (result != null)
                        return result;

                    Logger.Warn("[ExplosiveBelt] Options-спавн вернул null — пробую строковую перегрузку.");
                }
                catch (Exception e)
                {
                    Exception inner = e.InnerException ?? e;
                    Logger.Warn("[ExplosiveBelt] Options-спавн не удался (" + inner.Message + ") — строковая перегрузка.");
                }
            }

            ParameterInfo[] ps = _spawnMethod.GetParameters();
            if (ps.Length == 4)
                return _spawnMethod.Invoke(null, new object[] { schematicName, position, rotation, Vector3.one });
            if (ps.Length == 3 && ps[2].ParameterType == typeof(Quaternion))
                return _spawnMethod.Invoke(null, new object[] { schematicName, position, rotation });
            if (ps.Length == 3)
                return _spawnMethod.Invoke(null, new object[] { schematicName, position, rotation.eulerAngles });
            return _spawnMethod.Invoke(null, new object[] { schematicName, position });
        }

        private static void SetProp(object target, string name, object value)
        {
            PropertyInfo prop = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (prop != null && prop.CanWrite)
                prop.SetValue(target, value, null);
        }

        /// <summary>
        /// Полное уничтожение схематика: вызывает публичный Destroy() MER
        /// (внутри — NetworkServer.Destroy), с фолбэком на Object.Destroy,
        /// у которого OnDestroy MER также выполняет NetworkServer.Destroy.
        /// </summary>
        public static void Destroy(object schematicHandle)
        {
            if (schematicHandle == null)
                return;

            try
            {
                if (_destroyMethod != null && _schematicType != null && _schematicType.IsInstanceOfType(schematicHandle))
                {
                    _destroyMethod.Invoke(schematicHandle, null);
                    return;
                }

                MethodInfo runtimeDestroy = schematicHandle.GetType()
                    .GetMethod("Destroy", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                if (runtimeDestroy != null)
                {
                    runtimeDestroy.Invoke(schematicHandle, null);
                    return;
                }

                if (schematicHandle is Component component && component != null)
                {
                    UnityEngine.Object.Destroy(component.gameObject);
                    return;
                }

                Logger.Warn("[ExplosiveBelt] Не удалось уничтожить схематик: подходящий метод Destroy не найден.");
            }
            catch (Exception e)
            {
                Logger.Error("[ExplosiveBelt] Ошибка уничтожения схематика: " + e);
                try
                {
                    if (schematicHandle is Component c && c != null)
                        UnityEngine.Object.Destroy(c.gameObject);
                }
                catch
                {
                    // Последняя попытка — игнорируем.
                }
            }
        }
    }
}
