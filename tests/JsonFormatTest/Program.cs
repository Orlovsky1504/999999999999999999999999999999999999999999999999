using System;
using System.Collections.Generic;
using System.Linq;
using Utf8Json;

// Стабы, точно повторяющие контракт членов MER, участвующих в десериализации
// Schematics/<name>/<name>.json (см. MER.Features.Serializable.Schematics):
//   SchematicObjectDataList, SchematicBlockData, BlockType, Vector3 (поля x/y/z).
// Тест доказывает: наш explosive_belt.json и эталонный реальный схематик
// (SCP559.json, 14.2.7-era) читаются одним и тем же сериализатором одинаково корректно.

namespace JsonFormatTest
{
    public struct Vector3
    {
        public float x;
        public float y;
        public float z;

        public override string ToString() => $"({x}, {y}, {z})";
    }

    public enum BlockType
    {
        Empty = 0,
        Primitive = 1,
        Light = 2,
        Pickup = 3,
        Workstation = 4,
        Schematic = 5,
        Teleport = 6,
        Locker = 7,
        Text = 8,
        Interactable = 9,
        Waypoint = 10,
    }

    public class SchematicObjectDataList
    {
        public string Path; // public field, как в MER
        public int RootObjectId { get; set; }
        public List<SchematicBlockData> Blocks { get; set; } = new List<SchematicBlockData>();
    }

    public class SchematicBlockData
    {
        public string Name { get; set; }
        public int ObjectId { get; set; }
        public int ParentId { get; set; }
        public string AnimatorName { get; set; }
        public Vector3 Position { get; set; }
        public Vector3 Rotation { get; set; }
        public Vector3 Scale { get; set; }
        public BlockType BlockType { get; set; }
        public Dictionary<string, object> Properties { get; set; }
    }

    public static class Program
    {
        private static int _failures;

        public static int Main(string[] args)
        {
            if (args.Length < 1)
            {
                Console.WriteLine("usage: JsonFormatTest <file.json> [<file2.json> ...]");
                return 2;
            }

            foreach (string path in args)
            {
                Console.WriteLine("=== " + path);
                try
                {
                    Validate(path);
                    Console.WriteLine("OK");
                }
                catch (Exception e)
                {
                    _failures++;
                    Console.WriteLine("FAIL: " + e.Message);
                }
            }

            Console.WriteLine(_failures == 0 ? "ALL PASSED" : $"{_failures} FAILED");
            return _failures == 0 ? 0 : 1;
        }

        private static void Validate(string path)
        {
            string json = System.IO.File.ReadAllText(path);
            SchematicObjectDataList data = JsonSerializer.Deserialize<SchematicObjectDataList>(json);

            Check(data != null, "данные не десериализовались");
            Check(data.RootObjectId != 0, "RootObjectId == 0");
            Check(data.Blocks != null && data.Blocks.Count > 0, "Blocks пуст");

            var ids = new HashSet<int>();
            foreach (SchematicBlockData b in data.Blocks)
            {
                Check(b.ObjectId != 0, "блок с ObjectId == 0");
                Check(ids.Add(b.ObjectId), $"дубликат ObjectId {b.ObjectId}");
                Check(!string.IsNullOrEmpty(b.Name), $"блок {b.ObjectId}: пустое Name");
                Check(b.BlockType == BlockType.Primitive || b.BlockType == BlockType.Empty,
                    $"блок {b.Name}: неожиданный BlockType {b.BlockType}");
                Check(b.Scale.x > 0 && b.Scale.y > 0 && b.Scale.z > 0,
                    $"блок {b.Name}: неположительный масштаб (в игре 14.2 отрицательный масштаб запрещён)");
            }

            // Все ParentId разрешимы: либо RootObjectId, либо ObjectId существующего блока.
            foreach (SchematicBlockData b in data.Blocks)
            {
                bool resolvable = b.ParentId == data.RootObjectId || ids.Contains(b.ParentId);
                Check(resolvable, $"блок {b.Name}: ParentId {b.ParentId} не разрешается");
            }

            // Воспроизводим логику SchematicBlockData.Create() для блоков-примитивов.
            foreach (SchematicBlockData b in data.Blocks.Where(x => x.BlockType == BlockType.Primitive))
            {
                Check(b.Properties != null, $"блок {b.Name}: нет Properties");

                int primitiveType = Convert.ToInt32(b.Properties["PrimitiveType"]); // как в MER
                Check(primitiveType >= 0 && primitiveType <= 5, $"блок {b.Name}: PrimitiveType {primitiveType} вне диапазона");

                string color = b.Properties["Color"].ToString();
                Check(color.Length == 8, $"блок {b.Name}: Color '{color}' не RRGGBBAA");

                int flags = Convert.ToByte(b.Properties["PrimitiveFlags"]);
                Check(flags >= 0 && flags <= 3, $"блок {b.Name}: PrimitiveFlags {flags} вне диапазона");
                // Значения битов SL: Collidable = 1, Visible = 2 (проверено по реальным схематикам
                // и RME-CustomObjects: «SCP:SL encodes Collidable as bit 1 and Visible as bit 2»).
                if (System.IO.Path.GetFileName(path).StartsWith("explosive_belt"))
                {
                    Check(flags == 2, $"блок {b.Name}: ожидался Visible-only (2), получено {flags} — пояс не должен иметь коллизий");
                }
                // Static (NetworkIsStatic) — опциональное свойство новых экспортёров;
                // для нашего пояса оно обязательно (производительность), для старых схематиков — нет.
                if (System.IO.Path.GetFileName(path).StartsWith("explosive_belt"))
                    Check(b.Properties.ContainsKey("Static"), $"блок {b.Name}: нет Static (производительность)");

                // AnimatorName может отсутствовать (null) — в MER защищено IsNullOrEmpty.
                string animator = b.AnimatorName;
                Check(animator == null || animator.Length >= 0, "AnimatorName");
            }

            Console.WriteLine($"  RootObjectId={data.RootObjectId}, блоков={data.Blocks.Count}");
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new Exception(message);
        }
    }
}
