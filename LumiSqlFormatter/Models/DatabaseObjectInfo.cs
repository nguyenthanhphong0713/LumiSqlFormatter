using System;

namespace LumiSqlFormatter.Models
{
    public enum DatabaseObjectKind
    {
        Procedure,
        Function,
        Table,
        View
    }

    public class DatabaseObjectInfo
    {
        public string Schema { get; set; } = "dbo";
        public string Name { get; set; } = string.Empty;
        public string TypeCode { get; set; } = string.Empty;
        public DatabaseObjectKind Kind { get; set; }

        public string FullName => string.IsNullOrEmpty(Schema) ? Name : $"{Schema}.{Name}";

        public string TypeBadge
        {
            get
            {
                switch (Kind)
                {
                    case DatabaseObjectKind.Procedure: return "PROC";
                    case DatabaseObjectKind.Function: return "FUNC";
                    case DatabaseObjectKind.Table: return "TABLE";
                    case DatabaseObjectKind.View: return "VIEW";
                    default: return "OBJ";
                }
            }
        }

        public string TypeDisplayName
        {
            get
            {
                switch (Kind)
                {
                    case DatabaseObjectKind.Procedure: return "Stored Procedure";
                    case DatabaseObjectKind.Function: return "Function";
                    case DatabaseObjectKind.Table: return "Table";
                    case DatabaseObjectKind.View: return "View";
                    default: return "Database Object";
                }
            }
        }

        public bool IsProcOrFunc => Kind == DatabaseObjectKind.Procedure || Kind == DatabaseObjectKind.Function;

        // Cached preview content (invalidated on DB switch or manual Refresh)
        public string CachedDefinition { get; set; }
        public string CachedSummary { get; set; }
        public DateTime? DefinitionFetchedAt { get; set; }
    }
}
