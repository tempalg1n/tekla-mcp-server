using System;
using System.Collections.Generic;
using TeklaMcp.Core;
using TeklaMcp.Core.Models;
using TSM = Tekla.Structures.Model;

namespace TeklaMcp.Tekla;

/// <summary>Live-Tekla implementation of <c>tekla_get_project_info</c> (issue #60 B3).</summary>
public sealed partial class TeklaModelService
{
    public ProjectInfoDto GetProjectInfo(IReadOnlyList<string>? udaNames = null)
    {
        var model = GetConnectedModel();
        RequireOpenModel();
        var pi = model.GetProjectInfo();
        if (pi == null)
            return new ProjectInfoDto { Backend = BackendName, Message = "Model.GetProjectInfo() returned null." };

        var dto = new ProjectInfoDto
        {
            ProjectNumber = pi.ProjectNumber ?? "",
            Name = pi.Name ?? "",
            Builder = pi.Builder ?? "",
            Designer = pi.Designer ?? "",
            Description = pi.Description ?? "",
            Object = pi.Object ?? "",
            Location = pi.Location ?? "",
            Address = pi.Address ?? "",
            PostalBox = pi.PostalBox ?? "",
            Town = pi.Town ?? "",
            Region = pi.Region ?? "",
            PostalCode = pi.PostalCode ?? "",
            Country = pi.Country ?? "",
            StartDate = pi.StartDate ?? "",
            EndDate = pi.EndDate ?? "",
            Info1 = pi.Info1 ?? "",
            Info2 = pi.Info2 ?? "",
            Guid = pi.GUID ?? "",
            Backend = BackendName,
        };

        if (udaNames != null && udaNames.Count > 0)
        {
            dto.Udas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rawName in udaNames)
            {
                var name = (rawName ?? "").Trim();
                if (name.Length == 0) continue;
                dto.Udas[name] = ReadProjectUda(pi, name);
            }
        }
        return dto;
    }

    private static string ReadProjectUda(TSM.ProjectInfo pi, string name)
    {
        var str = "";
        if (pi.GetUserProperty(name, ref str) && !string.IsNullOrEmpty(str)) return str;
        var i = 0;
        if (pi.GetUserProperty(name, ref i) && i != 0) return i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var d = 0.0;
        if (pi.GetUserProperty(name, ref d) && d != 0.0) return d.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return "";
    }
}
