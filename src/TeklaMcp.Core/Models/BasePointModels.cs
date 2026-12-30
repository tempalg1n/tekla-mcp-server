using System.Collections.Generic;

namespace TeklaMcp.Core.Models;

/// <summary>One Tekla project base point (issue #25 §4).</summary>
public sealed class BasePointInfo
{
    public int Id { get; set; }
    public string Guid { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string CoordinateSystem { get; set; } = "";
    public double NorthSouth { get; set; }
    public double EastWest { get; set; }
    public double Elevation { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double LocationInModelX { get; set; }
    public double LocationInModelY { get; set; }
    public double LocationInModelZ { get; set; }
    public double AngleToNorth { get; set; }
    public bool IsProjectBasePoint { get; set; }
    public bool IsCurrentBasePoint { get; set; }
    public bool IsLocked { get; set; }
}

/// <summary>Result of <c>tekla_list_base_points</c>.</summary>
public sealed class BasePointListResult
{
    public List<BasePointInfo> BasePoints { get; set; } = new List<BasePointInfo>();
    public string? ProjectBasePointGuid { get; set; }
    public string? CurrentBasePointGuid { get; set; }
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}
