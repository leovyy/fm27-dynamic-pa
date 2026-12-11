using System;
using System.Collections.Generic;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using SI.Core;
using SI.Interop;

internal static class PaManagedClub
{
    private const string CurrentTeam = "GameCurrentManagerClubTeam";
    private const string CurrentClub = CurrentTeam + ".Club";
    private static readonly string[] TeamNamePaths = { CurrentTeam + ".Name", CurrentTeam + ".LongName" };
    private static readonly Bindings.ValueChangedCallback Hydrate = (Bindings.ValueChangedCallback)
        new Action<Bindings.Key, TypedValue>((_, _) => { });
    private static readonly Dictionary<string, Bindings.Key> Keys = new();
    private static BindingSubsystem _bindings;
    private static Bindings.Key _root;

    internal static void Reset()
    {
        if (_bindings != null)
        {
            foreach (var key in Keys.Values)
            {
                var bound = key;
                try { _bindings.Unbind(ref bound, Hydrate); } catch { }
            }
        }
        Keys.Clear();
        _bindings = null;
        _root = default;
    }

    internal static bool TryRead(out uint uid, out string name, out string[] nativeNames)
    {
        uid = 0;
        name = null;
        nativeNames = Array.Empty<string>();
        if (!GameSubsystems.TryGet<BindingSubsystem>(out var bindings) || bindings == null) return false;
        var game = FindGame(bindings);
        if (game == null) return false;
        var root = game.Key;
        if (_bindings == null || _bindings.Pointer != bindings.Pointer || !_root.Equals(root))
        {
            Reset();
            _bindings = bindings;
            _root = root;
            foreach (string path in TeamNamePaths) AddBinding(path);
            AddBinding(CurrentClub);
        }

        var candidates = new List<string>();
        foreach (string path in TeamNamePaths)
        {
            var value = Read(path);
            string native = PaBindingDisplayName.Read(value?.AsString());
            if (string.IsNullOrWhiteSpace(native) || candidates.Contains(native)) continue;
            candidates.Add(native);
        }
        var club = Read(CurrentClub)?.Get()?.TryCast<FM.UI.ClubReference>();
        if (club != null) uid = ReadClubUid(club);
        name = candidates.Count > 0 ? candidates[0] : null;
        nativeNames = candidates.ToArray();
        return uid != 0 || nativeNames.Length != 0;
    }

    private static void AddBinding(string path)
    {
        var root = _root;
        var chars = Il2CppSystem.MemoryExtensions.AsSpan(path);
        try { Keys.Add(path, _bindings.Bind(ref root, ref chars, _bindings, Hydrate)); }
        catch (Il2CppInterop.Runtime.Il2CppException ex)
        {
            DynamicPaPlugin.Sink.LogDebug("DYNAMIC PA: 当前构建未绑定 " + path + "：" + ex.Message);
        }
    }

    private static TypedValue Read(string path)
    {
        if (!Keys.TryGetValue(path, out var key) || !_bindings.TryGetNode(ref key, out var node) || node == null) return null;
        var value = node.Value;
        return value == null || value.IsNull ? null : value;
    }

    private static Bindings.Node FindGame(BindingSubsystem bindings)
    {
        var root = bindings.m_root;
        if (root == null) return null;
        for (var child = root.FirstChild; child != null; child = child.NextSibling)
        {
            if (IsGame(child)) return child;
            for (var node = child.FirstChild; node != null; node = node.NextSibling)
                if (IsGame(node)) return node;
        }
        return null;
    }

    private static bool IsGame(Bindings.Node node) => string.Equals(node.Name, "game", StringComparison.OrdinalIgnoreCase)
        && node.Value != null;

    private static uint ReadClubUid(InteropReference club)
    {
        var fields = club.m_id;
        var properties = PropertyIdentifierSet.Instance?.m_idToInfo;
        if (fields == null || properties == null) return 0;
        uint uid = 0;
        foreach (var field in fields)
        {
            if (!properties.TryGetValue(field.ID, out var info)) continue;
            string property = info?.Name;
            if (property != "UID" && property != "UniqueID" && property != "ClubUniqueID") continue;
            if (field.Value <= 0 || uid != 0 && uid != (uint)field.Value) return 0;
            uid = (uint)field.Value;
        }
        return uid;
    }
}
