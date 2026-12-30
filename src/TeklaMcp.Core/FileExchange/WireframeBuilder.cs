using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Core.FileExchange;

/// <summary>
/// Builds a deduplicated analytical/wireframe centreline graph (nodes merged within tolerance via
/// spatial-grid hashing) for exporting steel frames to external FEM programs (issue #48 §6).
/// </summary>
public sealed class WireframeBuilder
{
    private readonly double _tolerance;
    private readonly double _tolSq;
    private readonly double _cellSize;
    private readonly Dictionary<(long, long, long), List<int>> _grid = new Dictionary<(long, long, long), List<int>>();
    private readonly List<WireframeNode> _nodes = new List<WireframeNode>();
    private readonly List<WireframeMember> _members = new List<WireframeMember>();

    public WireframeBuilder(double toleranceMm = 5.0)
    {
        _tolerance = Math.Max(0.01, toleranceMm);
        _tolSq = _tolerance * _tolerance;
        _cellSize = _tolerance;
    }

    public int NodeCount => _nodes.Count;
    public int MemberCount => _members.Count;

    public int GetOrAddNode(Point3D p)
    {
        var cx = (long)Math.Floor(p.X / _cellSize);
        var cy = (long)Math.Floor(p.Y / _cellSize);
        var cz = (long)Math.Floor(p.Z / _cellSize);
        for (var dx = -1; dx <= 1; dx++)
            for (var dy = -1; dy <= 1; dy++)
                for (var dz = -1; dz <= 1; dz++)
                {
                    if (!_grid.TryGetValue((cx + dx, cy + dy, cz + dz), out var bucket)) continue;
                    foreach (var idx in bucket)
                    {
                        var n = _nodes[idx];
                        var ex = n.X - p.X;
                        var ey = n.Y - p.Y;
                        var ez = n.Z - p.Z;
                        if (ex * ex + ey * ey + ez * ez <= _tolSq)
                            return n.Id;
                    }
                }

        var id = _nodes.Count + 1;
        _nodes.Add(new WireframeNode
        {
            Id = id,
            X = Math.Round(p.X, 2),
            Y = Math.Round(p.Y, 2),
            Z = Math.Round(p.Z, 2),
        });
        var key = (cx, cy, cz);
        if (!_grid.TryGetValue(key, out var list))
        {
            list = new List<int>();
            _grid[key] = list;
        }
        list.Add(id - 1);
        return id;
    }

    public void AddMember(
        string guid,
        int id,
        string type,
        string name,
        string profile,
        string material,
        string @class,
        int? phase,
        string assemblyPos,
        Point3D start,
        Point3D end,
        double rotationOffset)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var dz = end.Z - start.Z;
        var length = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        if (length < 1e-3) return;
        var n1 = GetOrAddNode(start);
        var n2 = GetOrAddNode(end);
        if (n1 == n2) return;
        _members.Add(new WireframeMember
        {
            Guid = guid ?? "",
            Id = id,
            Type = type ?? "",
            Name = name ?? "",
            Profile = profile ?? "",
            Material = material ?? "",
            Class = @class ?? "",
            Phase = phase,
            AssemblyPos = assemblyPos ?? "",
            StartNode = n1,
            EndNode = n2,
            LengthMm = Math.Round(length, 2),
            RotationOffset = Math.Round(rotationOffset, 2),
        });
    }

    public WireframeDocument Build(string modelName) => new WireframeDocument
    {
        ModelName = modelName ?? "",
        Units = "mm",
        NodeToleranceMm = _tolerance,
        Nodes = _nodes,
        Members = _members,
    };

    /// <summary>Zero-dependency UTF-8 JSON serializer safe across <c>netstandard2.0</c>, <c>net48</c> and <c>net8.0</c>.</summary>
    public string ToJson(string modelName)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder(256 + _nodes.Count * 48 + _members.Count * 160);
        sb.Append("{\n");
        sb.Append("  \"modelName\": ").Append(JsonString(modelName ?? "")).Append(",\n");
        sb.Append("  \"units\": \"mm\",\n");
        sb.Append("  \"nodeToleranceMm\": ").Append(_tolerance.ToString(inv)).Append(",\n");
        sb.Append("  \"nodes\": [\n");
        for (var i = 0; i < _nodes.Count; i++)
        {
            var n = _nodes[i];
            sb.Append("    { \"id\": ").Append(n.Id.ToString(inv))
              .Append(", \"x\": ").Append(n.X.ToString(inv))
              .Append(", \"y\": ").Append(n.Y.ToString(inv))
              .Append(", \"z\": ").Append(n.Z.ToString(inv)).Append(" }");
            sb.Append(i < _nodes.Count - 1 ? ",\n" : "\n");
        }
        sb.Append("  ],\n");
        sb.Append("  \"members\": [\n");
        for (var i = 0; i < _members.Count; i++)
        {
            var m = _members[i];
            sb.Append("    { \"guid\": ").Append(JsonString(m.Guid))
              .Append(", \"id\": ").Append(m.Id.ToString(inv))
              .Append(", \"type\": ").Append(JsonString(m.Type))
              .Append(", \"name\": ").Append(JsonString(m.Name))
              .Append(", \"profile\": ").Append(JsonString(m.Profile))
              .Append(", \"material\": ").Append(JsonString(m.Material))
              .Append(", \"class\": ").Append(JsonString(m.Class))
              .Append(", \"phase\": ").Append(m.Phase.HasValue ? m.Phase.Value.ToString(inv) : "null")
              .Append(", \"assemblyPos\": ").Append(JsonString(m.AssemblyPos))
              .Append(", \"startNode\": ").Append(m.StartNode.ToString(inv))
              .Append(", \"endNode\": ").Append(m.EndNode.ToString(inv))
              .Append(", \"lengthMm\": ").Append(m.LengthMm.ToString(inv))
              .Append(", \"rotationOffset\": ").Append(m.RotationOffset.ToString(inv)).Append(" }");
            sb.Append(i < _members.Count - 1 ? ",\n" : "\n");
        }
        sb.Append("  ]\n}");
        return sb.ToString();
    }

    private static string JsonString(string s)
    {
        var sb = new StringBuilder(s.Length + 2);
        sb.Append('"');
        foreach (var c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
        return sb.ToString();
    }
}
