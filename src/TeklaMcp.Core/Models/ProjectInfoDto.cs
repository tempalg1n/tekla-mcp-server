using System.Collections.Generic;

namespace TeklaMcp.Core.Models;

/// <summary>Flat snapshot of <c>Model.GetProjectInfo()</c> plus optional project UDAs (issue #60 B3).</summary>
public sealed class ProjectInfoDto
{
    public string ProjectNumber { get; set; } = "";
    public string Name { get; set; } = "";
    public string Builder { get; set; } = "";
    public string Designer { get; set; } = "";
    public string Description { get; set; } = "";
    public string Object { get; set; } = "";
    public string Location { get; set; } = "";
    public string Address { get; set; } = "";
    public string PostalBox { get; set; } = "";
    public string Town { get; set; } = "";
    public string Region { get; set; } = "";
    public string PostalCode { get; set; } = "";
    public string Country { get; set; } = "";
    public string StartDate { get; set; } = "";
    public string EndDate { get; set; } = "";
    public string Info1 { get; set; } = "";
    public string Info2 { get; set; } = "";
    public string Guid { get; set; } = "";
    public Dictionary<string, string>? Udas { get; set; }
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}
