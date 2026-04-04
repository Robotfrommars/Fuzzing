using System;
using System.IO;

#nullable disable

namespace Terraria
{
    // Entity must be defined before the classes that extend it
    public class Entity
    {
        public int  whoAmI;
        public bool active;
    }

    public class Item
    {
        public int  type;
        public int  netID;
        public int  stack    = 1;
        public int  prefix;
        public bool favorited;
        public int  wingSlot;
        public bool IsAir => type <= 0;
        public Terraria.ModLoader.ModItem ModItem => null;

        public void SetDefaults(int t) { type = t; netID = t; }
        public void netDefaults(int t) { type = t; netID = t; }
        public void Prefix(int p)      { prefix = p; }

        public T GetGlobalItem<T>() where T : Terraria.ModLoader.GlobalItem => null;
        public bool TryGetGlobalItem<T>(T template, out T result)
            where T : Terraria.ModLoader.GlobalItem
        { result = null; return false; }
    }

    public class Chest
    {
        public Item[] item = new Item[40];
        public Chest()
        {
            for (int i = 0; i < item.Length; i++)
                item[i] = new Item();
        }
    }

    public class Player : Entity
    {
        public string name         = "";
        public byte   difficulty;
        public int    hair;
        public byte   hairDye;
        public byte   skinVariant;
        public int    statLife;
        public int    statLifeMax;
        public int    statMana;
        public int    statManaMax;
        public int    taxMoney;
        public int    loadStatus;
        public int    lavaMax;
        public int    lavaTime;
        public bool   noFallDmg;
        public bool   pStone;
        public int    wingsLogic;
        public Item   equippedWings = new Item();
        public Item[] armor         = new Item[20];
        public Item[] inventory     = new Item[59];
        public Item[] dye           = new Item[10];
        public Item[] miscEquips    = new Item[5];
        public Item[] miscDyes      = new Item[5];
        public Chest  bank          = new Chest();
        public Chest  bank2         = new Chest();
        public Chest  bank3         = new Chest();
        public Chest  bank4         = new Chest();
        public Item   trashItem     = new Item();
        public int[]  buffType      = new int[22];
        public int[]  buffTime      = new int[22];

        public void FixLoadedData() { }
        public void ResetEffects()  { }
    }

    public class NPC : Entity
    {
        public int type;
    }

    public class Projectile : Entity
    {
        public int type;
        public int owner;
    }
}

namespace Terraria.ModLoader
{
    public abstract class Mod
    {
        public virtual string Name => "";
    }

    public abstract class ModItem
    {
        public abstract string Name { get; }
        public abstract Mod    Mod  { get; }
        public int    Type     => 0;
        public string FullName => $"{Mod.Name}/{Name}";
        public virtual void SaveData(IO.TagCompound tag)    { }
        public virtual void LoadData(IO.TagCompound tag)    { }
        public virtual void NetSend(BinaryWriter writer)    { }
        public virtual void NetReceive(BinaryReader reader) { }
    }

    public abstract class ModPrefix
    {
        public abstract string Name { get; }
        public abstract Mod    Mod  { get; }
        public int    Type     => 0;
        public string FullName => $"{Mod.Name}/{Name}";
    }

    public abstract class ModBuff
    {
        public abstract string Name { get; }
        public abstract Mod    Mod  { get; }
        public int Type => 0;
    }

    public abstract class ModHair
    {
        public abstract string Name { get; }
        public abstract Mod    Mod  { get; }
        public int    Type     => 0;
        public string FullName => $"{Mod.Name}/{Name}";
    }

    public abstract class GlobalItem
    {
        public abstract string Name { get; }
        public abstract Mod    Mod  { get; }
        public string FullName => $"{Mod.Name}/{Name}";
        public virtual void SaveData(Terraria.Item item, IO.TagCompound tag)    { }
        public virtual void LoadData(Terraria.Item item, IO.TagCompound tag)    { }
        public virtual void NetSend(Terraria.Item item, BinaryWriter writer)    { }
        public virtual void NetReceive(Terraria.Item item, BinaryReader reader) { }
    }
}

namespace Terraria.ModLoader.IO
{
    // Stub only — real TagCompound lives in TerrariaInstrumented.
    public class TagCompound { }
}

namespace Terraria.ModLoader.Exceptions
{
    public class CustomModDataException : Exception
    {
        public CustomModDataException(object mod, string message, Exception inner)
            : base(message, inner) { }
    }
}

namespace Terraria.IO
{
    public enum FileType { None = 0, Map = 1, World = 2, Player = 3 }

    public abstract class FileData
    {
        public string Name        { get; set; } = "";
        public string Path        { get; protected set; } = "";
        protected bool _isCloudSave;
        public bool IsCloudSave   => _isCloudSave;
        protected string _path    = "";

        protected FileData(string fileType) { }
        protected FileData(string fileType, string path, bool cloudSave)
        {
            _path        = path;
            Path         = path;
            _isCloudSave = cloudSave;
        }

        public abstract void SetAsActive();
        public virtual  void MoveToCloud() { }
        public virtual  void MoveToLocal() { }
    }
}
