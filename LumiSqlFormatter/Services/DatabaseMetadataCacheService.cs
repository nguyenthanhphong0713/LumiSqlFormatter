using System;
using System.Collections.Generic;
using System.Data;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Threading.Tasks;
using LumiSqlFormatter.Models;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace LumiSqlFormatter.Services
{
    public class ConnectionContextInfo
    {
        public string Server { get; set; }
        public string Database { get; set; }
        public string ConnectionString { get; set; }
        public IDbConnection ActiveConnection { get; set; }
        public object ServerConnection { get; set; }
        public object UIConnectionInfo { get; set; }
    }

    /// <summary>
    /// Service responsible for inspecting database metadata (Stored Procedures & Functions)
    /// from the active SSMS connection and caching them in-memory to preserve exact canonical casing.
    /// Supports automatic re-caching on database switch and asynchronous manual refresh.
    /// </summary>
    public class DatabaseMetadataCacheService
    {
        private static readonly Lazy<DatabaseMetadataCacheService> _instance =
            new Lazy<DatabaseMetadataCacheService>(() => new DatabaseMetadataCacheService());
        public static DatabaseMetadataCacheService Instance => _instance.Value;

        private readonly object _lock = new object();
        private Dictionary<string, string> _cachedProcsAndFuncs =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, DatabaseObjectInfo> _cachedObjects =
            new Dictionary<string, DatabaseObjectInfo>(StringComparer.OrdinalIgnoreCase);

        public string CurrentServer { get; private set; } = string.Empty;
        public string CurrentDatabase { get; private set; } = string.Empty;
        public int CachedCount
        {
            get
            {
                lock (_lock)
                {
                    return _cachedProcsAndFuncs.Count;
                }
            }
        }

        public int CachedObjectsCount
        {
            get
            {
                lock (_lock)
                {
                    return _cachedObjects.Count;
                }
            }
        }
        public DateTime? LastRefreshedTime { get; private set; }
        public bool IsRefreshing { get; private set; }

        public event EventHandler CacheUpdated;

        private DateTime _lastChangeCheck = DateTime.MinValue;

        private DatabaseMetadataCacheService()
        {
        }

        /// <summary>
        /// Checks if a word is a known procedure or function in the database metadata cache.
        /// If found, outputs the canonical casing defined in the database catalog.
        /// </summary>
        public bool TryGetCanonicalName(string word, out string canonicalName)
        {
            canonicalName = null;
            if (string.IsNullOrEmpty(word))
                return false;

            lock (_lock)
            {
                return _cachedProcsAndFuncs.TryGetValue(word, out canonicalName);
            }
        }

        /// <summary>
        /// Looks up a cached database object (Procedure, Function, Table, or View) by name or schema.name.
        /// </summary>
        public bool TryGetDatabaseObject(string identifier, out DatabaseObjectInfo info)
        {
            info = null;
            if (string.IsNullOrWhiteSpace(identifier))
                return false;

            string normalized = identifier.Replace("[", string.Empty).Replace("]", string.Empty).Trim();
            if (string.IsNullOrEmpty(normalized))
                return false;

            lock (_lock)
            {
                return _cachedObjects.TryGetValue(normalized, out info);
            }
        }

        /// <summary>
        /// Checks if the active database or connection has changed.
        /// If changed, clears the current cache and schedules an asynchronous re-cache.
        /// Throttled to avoid inspecting SSMS connection more than once per 1.5 seconds.
        /// </summary>
        public async Task CheckAndRefreshIfDatabaseChangedAsync()
        {
            if (IsRefreshing)
                return;

            var now = DateTime.Now;
            if ((now - _lastChangeCheck).TotalMilliseconds < 1500)
                return;

            _lastChangeCheck = now;

            try
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                var connInfo = ResolveActiveConnectionInfo();
                await Task.Yield();

                if (connInfo == null || (string.IsNullOrEmpty(connInfo.Server) && string.IsNullOrEmpty(connInfo.Database)))
                    return;

                bool changed = false;
                lock (_lock)
                {
                    if (!string.Equals(connInfo.Database, CurrentDatabase, StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(connInfo.Server, CurrentServer, StringComparison.OrdinalIgnoreCase))
                    {
                        changed = true;
                    }
                }

                if (changed)
                {
                    // Database context changed -> Clear cache and re-cache
                    lock (_lock)
                    {
                        _cachedProcsAndFuncs.Clear();
                        _cachedObjects.Clear();
                        CurrentServer = connInfo.Server ?? string.Empty;
                        CurrentDatabase = connInfo.Database ?? string.Empty;
                    }

                    CacheUpdated?.Invoke(this, EventArgs.Empty);

                    await RefreshCacheInternalAsync(connInfo, false);
                }
            }
            catch
            {
                // Ignore background inspection errors
            }
        }

        /// <summary>
        /// Performs manual or automatic refresh of the database objects cache.
        /// Queries sys.objects in background without blocking the UI.
        /// </summary>
        public async Task RefreshCacheAsync(bool isManualTrigger = false)
        {
            if (IsRefreshing)
                return;

            IsRefreshing = true;
            try
            {
                if (isManualTrigger)
                {
                    ShowStatus("Lumi SQL: Đang nạp danh sách Stored Procedures & Functions từ database...");
                }

                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                var connInfo = ResolveActiveConnectionInfo();
                await Task.Yield();

                if (connInfo == null ||
                    (string.IsNullOrEmpty(connInfo.ConnectionString) &&
                     connInfo.ActiveConnection == null &&
                     connInfo.ServerConnection == null &&
                     string.IsNullOrEmpty(connInfo.Server)))
                {
                    if (isManualTrigger)
                    {
                        ShowStatus("Lumi SQL: Không tìm thấy kết nối database active để làm mới cache.");
                    }
                    return;
                }

                await Task.Run(() => RefreshCacheInternal(connInfo, isManualTrigger));
            }
            catch (Exception ex)
            {
                if (isManualTrigger)
                {
                    ShowStatus($"Lumi SQL: Lỗi làm mới cache database: {ex.Message}");
                }
            }
            finally
            {
                IsRefreshing = false;
            }
        }

        private async Task RefreshCacheInternalAsync(ConnectionContextInfo connInfo, bool isManualTrigger)
        {
            if (IsRefreshing)
                return;

            IsRefreshing = true;
            try
            {
                await Task.Run(() => RefreshCacheInternal(connInfo, isManualTrigger));
            }
            finally
            {
                IsRefreshing = false;
            }
        }

        private void RefreshCacheInternal(ConnectionContextInfo connInfo, bool isManualTrigger)
        {
            var newCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var newObjects = new Dictionary<string, DatabaseObjectInfo>(StringComparer.OrdinalIgnoreCase);
            bool querySuccess = false;
            string lastErrorMessage = null;

            string objectsSelect = "SELECT SCHEMA_NAME(schema_id) AS schema_name, name, RTRIM(type) AS obj_type FROM sys.objects WHERE type IN ('P', 'PC', 'FN', 'FS', 'FT', 'IF', 'TF', 'AF', 'X', 'U', 'V');";
            string script = !string.IsNullOrEmpty(connInfo.Database)
                ? $"USE [{connInfo.Database.Replace("]", "]]")}]; SELECT DB_NAME(); {objectsSelect}"
                : $"SELECT DB_NAME(); {objectsSelect}";

            // Strategy 1: Use SMO ServerConnection if available (SSMS native, supports all auth, MFA, tokens, encryption)
            if (connInfo.ServerConnection != null)
            {
                try
                {
                    var serverConn = connInfo.ServerConnection;
                    var isOpenProp = serverConn.GetType().GetProperty("IsOpen", BindingFlags.Public | BindingFlags.Instance);
                    bool isOpen = isOpenProp != null && (bool)isOpenProp.GetValue(serverConn);
                    if (!isOpen)
                    {
                        var connectMethod = serverConn.GetType().GetMethod("Connect", Type.EmptyTypes);
                        connectMethod?.Invoke(serverConn, null);
                    }

                    if (!string.IsNullOrEmpty(connInfo.Database))
                    {
                        try
                        {
                            var changeDbMethod = serverConn.GetType().GetMethod("ChangeDatabase", new[] { typeof(string) });
                            changeDbMethod?.Invoke(serverConn, new object[] { connInfo.Database });
                        }
                        catch { }
                    }

                    var execMethod = serverConn.GetType().GetMethod("ExecuteWithResults", new[] { typeof(string) });
                    if (execMethod != null)
                    {
                        var ds = execMethod.Invoke(serverConn, new object[] { script }) as DataSet;
                        if (ds != null && ds.Tables.Count > 0)
                        {
                            DataTable objTable = ds.Tables[0];
                            if (ds.Tables.Count > 1)
                            {
                                if (ds.Tables[0].Rows.Count > 0 && !ds.Tables[0].Rows[0].IsNull(0))
                                {
                                    string resolvedDb = ds.Tables[0].Rows[0][0].ToString();
                                    if (!string.IsNullOrEmpty(resolvedDb))
                                    {
                                        connInfo.Database = resolvedDb;
                                    }
                                }
                                objTable = ds.Tables[1];
                            }

                            foreach (DataRow row in objTable.Rows)
                            {
                                string schema = row.Table.Columns.Count >= 3 && !row.IsNull(0) ? row[0].ToString() : "dbo";
                                string name = row.Table.Columns.Count >= 3 ? (!row.IsNull(1) ? row[1].ToString() : null) : (!row.IsNull(0) ? row[0].ToString() : null);
                                string typeCode = row.Table.Columns.Count >= 3 && !row.IsNull(2) ? row[2].ToString().Trim() : "P";
                                AddCatalogRow(schema, name, typeCode, newCache, newObjects);
                            }
                            querySuccess = true;
                        }
                    }

                    if (string.IsNullOrEmpty(connInfo.Database))
                    {
                        var curDbProp = serverConn.GetType().GetProperty("CurrentDatabase", BindingFlags.Public | BindingFlags.Instance) ??
                                        serverConn.GetType().GetProperty("DatabaseName", BindingFlags.Public | BindingFlags.Instance);
                        connInfo.Database = curDbProp?.GetValue(serverConn) as string;
                    }
                }
                catch (Exception ex)
                {
                    lastErrorMessage = ex.InnerException?.Message ?? ex.Message;
                }
            }

            // Strategy 2: Use active SSMS IDbConnection directly
            if (!querySuccess && connInfo.ActiveConnection != null)
            {
                try
                {
                    if (connInfo.ActiveConnection.State != ConnectionState.Open)
                    {
                        connInfo.ActiveConnection.Open();
                    }

                    string resolvedDb = connInfo.Database;
                    ExecuteMetadataQuery(connInfo.ActiveConnection, newCache, newObjects, ref resolvedDb);
                    querySuccess = true;

                    if (!string.IsNullOrEmpty(resolvedDb))
                    {
                        connInfo.Database = resolvedDb;
                    }
                    else if (string.IsNullOrEmpty(connInfo.Database))
                    {
                        connInfo.Database = connInfo.ActiveConnection.Database;
                    }
                }
                catch (Exception ex)
                {
                    lastErrorMessage = ex.Message;
                }
            }

            // Strategy 3: Try Microsoft.Data.SqlClient
            if (!querySuccess && !string.IsNullOrEmpty(connInfo.ConnectionString))
            {
                Type mdsConnType = GetMicrosoftDataSqlClientConnectionType();
                if (mdsConnType != null)
                {
                    try
                    {
                        using (var mdsConn = (IDbConnection)Activator.CreateInstance(mdsConnType, connInfo.ConnectionString))
                        {
                            mdsConn.Open();
                            string resolvedDb = connInfo.Database;
                            ExecuteMetadataQuery(mdsConn, newCache, newObjects, ref resolvedDb);
                            querySuccess = true;

                            if (!string.IsNullOrEmpty(resolvedDb))
                            {
                                connInfo.Database = resolvedDb;
                            }
                            else if (string.IsNullOrEmpty(connInfo.Database))
                            {
                                connInfo.Database = mdsConn.Database;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        lastErrorMessage = ex.Message;
                    }
                }
            }

            // Strategy 4: Standard System.Data.SqlClient.SqlConnection
            if (!querySuccess && !string.IsNullOrEmpty(connInfo.ConnectionString))
            {
                try
                {
                    using (var sqlConn = new System.Data.SqlClient.SqlConnection(connInfo.ConnectionString))
                    {
                        sqlConn.Open();
                        string resolvedDb = connInfo.Database;
                        ExecuteMetadataQuery(sqlConn, newCache, newObjects, ref resolvedDb);
                        querySuccess = true;

                        if (!string.IsNullOrEmpty(resolvedDb))
                        {
                            connInfo.Database = resolvedDb;
                        }
                        else if (string.IsNullOrEmpty(connInfo.Database))
                        {
                            connInfo.Database = sqlConn.Database;
                        }
                    }
                }
                catch (Exception ex)
                {
                    lastErrorMessage = ex.Message;

                    if (!connInfo.ConnectionString.Contains("Encrypt=False"))
                    {
                        try
                        {
                            string fallbackConnStr = connInfo.ConnectionString + ";Encrypt=False;";
                            using (var sqlConn = new System.Data.SqlClient.SqlConnection(fallbackConnStr))
                            {
                                sqlConn.Open();
                                string resolvedDb = connInfo.Database;
                                ExecuteMetadataQuery(sqlConn, newCache, newObjects, ref resolvedDb);
                                querySuccess = true;

                                if (!string.IsNullOrEmpty(resolvedDb))
                                {
                                    connInfo.Database = resolvedDb;
                                }
                                else if (string.IsNullOrEmpty(connInfo.Database))
                                {
                                    connInfo.Database = sqlConn.Database;
                                }
                            }
                        }
                        catch (Exception ex2)
                        {
                            lastErrorMessage = ex2.Message;
                        }
                    }
                }
            }

            if (querySuccess)
            {
                lock (_lock)
                {
                    _cachedProcsAndFuncs = newCache;
                    _cachedObjects = newObjects;
                    CurrentServer = connInfo.Server ?? string.Empty;
                    CurrentDatabase = connInfo.Database ?? string.Empty;
                    LastRefreshedTime = DateTime.Now;
                }

                if (isManualTrigger)
                {
                    string dbName = string.IsNullOrEmpty(CurrentDatabase) ? "Database" : CurrentDatabase;
                    ShowStatus($"Lumi SQL: Đã làm mới cache [{dbName}] ({newCache.Count} procedures & functions, {newObjects.Count} entries).");
                }

                CacheUpdated?.Invoke(this, EventArgs.Empty);
            }
            else if (isManualTrigger)
            {
                string detail = !string.IsNullOrEmpty(lastErrorMessage) ? $" ({lastErrorMessage})" : "";
                ShowStatus($"Lumi SQL: Không thể truy vấn sys.objects trên kết nối hiện tại{detail}.");
            }
        }

        private static Type GetMicrosoftDataSqlClientConnectionType()
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm.GetName().Name.StartsWith("Microsoft.Data.SqlClient", StringComparison.OrdinalIgnoreCase))
                {
                    var t = asm.GetType("Microsoft.Data.SqlClient.SqlConnection");
                    if (t != null)
                        return t;
                }
            }
            return null;
        }

        private static void AddCatalogRow(
            string schema,
            string name,
            string typeCode,
            Dictionary<string, string> procsAndFuncs,
            Dictionary<string, DatabaseObjectInfo> objectsDict)
        {
            if (string.IsNullOrEmpty(name))
                return;

            string resolvedSchema = string.IsNullOrEmpty(schema) ? "dbo" : schema;
            string code = (typeCode ?? string.Empty).Trim().ToUpperInvariant();

            DatabaseObjectKind kind;
            if (code == "U")
            {
                kind = DatabaseObjectKind.Table;
            }
            else if (code == "V")
            {
                kind = DatabaseObjectKind.View;
            }
            else if (code == "FN" || code == "FS" || code == "FT" || code == "IF" || code == "TF" || code == "AF")
            {
                kind = DatabaseObjectKind.Function;
                procsAndFuncs[name] = name;
            }
            else
            {
                kind = DatabaseObjectKind.Procedure;
                procsAndFuncs[name] = name;
            }

            var info = new DatabaseObjectInfo
            {
                Schema = resolvedSchema,
                Name = name,
                TypeCode = code,
                Kind = kind
            };

            objectsDict[info.FullName] = info;
            if (!objectsDict.ContainsKey(name) || string.Equals(resolvedSchema, "dbo", StringComparison.OrdinalIgnoreCase))
            {
                objectsDict[name] = info;
            }
        }

        private void ExecuteMetadataQuery(
            IDbConnection conn,
            Dictionary<string, string> targetDict,
            Dictionary<string, DatabaseObjectInfo> targetObjects,
            ref string databaseName)
        {
            if (!string.IsNullOrEmpty(databaseName))
            {
                try
                {
                    if (!string.Equals(conn.Database, databaseName, StringComparison.OrdinalIgnoreCase))
                    {
                        conn.ChangeDatabase(databaseName);
                    }
                }
                catch { }
            }

            string objectsSelect = "SELECT SCHEMA_NAME(schema_id) AS schema_name, name, RTRIM(type) AS obj_type FROM sys.objects WHERE type IN ('P', 'PC', 'FN', 'FS', 'FT', 'IF', 'TF', 'AF', 'X', 'U', 'V');";
            string script = !string.IsNullOrEmpty(databaseName)
                ? $"USE [{databaseName.Replace("]", "]]")}]; SELECT DB_NAME(); {objectsSelect}"
                : $"SELECT DB_NAME(); {objectsSelect}";

            try
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = script;
                    cmd.CommandTimeout = 15;
                    using (var reader = cmd.ExecuteReader())
                    {
                        if (reader.Read() && !reader.IsDBNull(0))
                        {
                            string resolved = reader.GetString(0);
                            if (!string.IsNullOrEmpty(resolved))
                            {
                                databaseName = resolved;
                            }
                        }

                        if (reader.NextResult())
                        {
                            while (reader.Read())
                            {
                                string schema = reader.FieldCount >= 3 && !reader.IsDBNull(0) ? reader.GetString(0) : "dbo";
                                string name = reader.FieldCount >= 3 ? (!reader.IsDBNull(1) ? reader.GetString(1) : null) : (!reader.IsDBNull(0) ? reader.GetString(0) : null);
                                string typeCode = reader.FieldCount >= 3 && !reader.IsDBNull(2) ? reader.GetString(2) : "P";
                                AddCatalogRow(schema, name, typeCode, targetDict, targetObjects);
                            }
                        }
                    }
                }
            }
            catch
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = objectsSelect;
                    cmd.CommandTimeout = 15;
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            string schema = reader.FieldCount >= 3 && !reader.IsDBNull(0) ? reader.GetString(0) : "dbo";
                            string name = reader.FieldCount >= 3 ? (!reader.IsDBNull(1) ? reader.GetString(1) : null) : (!reader.IsDBNull(0) ? reader.GetString(0) : null);
                            string typeCode = reader.FieldCount >= 3 && !reader.IsDBNull(2) ? reader.GetString(2) : "P";
                            AddCatalogRow(schema, name, typeCode, targetDict, targetObjects);
                        }
                    }
                }

                if (string.IsNullOrEmpty(databaseName))
                {
                    try { databaseName = conn.Database; } catch { }
                }
            }
        }

        public class ObjectPreviewResult
        {
            public bool Success { get; set; }
            public string Definition { get; set; }
            public string Summary { get; set; }
            public bool FromCache { get; set; }
            public DateTime? FetchedAt { get; set; }
            public string ErrorMessage { get; set; }
        }

        /// <summary>
        /// Fetches the T-SQL definition (Procedures, Functions, Views) or CREATE TABLE schema (Tables)
        /// from cache or directly from SQL Server when forceRefresh is true.
        /// </summary>
        public async Task<ObjectPreviewResult> GetObjectPreviewAsync(DatabaseObjectInfo obj, bool forceRefresh = false)
        {
            if (obj == null)
            {
                return new ObjectPreviewResult { Success = false, ErrorMessage = "Object is null." };
            }

            if (!forceRefresh && !string.IsNullOrEmpty(obj.CachedDefinition))
            {
                return new ObjectPreviewResult
                {
                    Success = true,
                    Definition = obj.CachedDefinition,
                    Summary = obj.CachedSummary,
                    FromCache = true,
                    FetchedAt = obj.DefinitionFetchedAt
                };
            }

            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            var connInfo = ResolveActiveConnectionInfo();
            await Task.Yield();

            if (connInfo == null ||
                (string.IsNullOrEmpty(connInfo.ConnectionString) &&
                 connInfo.ActiveConnection == null &&
                 connInfo.ServerConnection == null))
            {
                return new ObjectPreviewResult
                {
                    Success = false,
                    ErrorMessage = "Không tìm thấy kết nối database active."
                };
            }

            return await Task.Run(() => FetchObjectPreviewInternal(connInfo, obj));
        }

        private ObjectPreviewResult FetchObjectPreviewInternal(ConnectionContextInfo connInfo, DatabaseObjectInfo obj)
        {
            string escapedFull = $"[{obj.Schema.Replace("]", "]]")}].[{obj.Name.Replace("]", "]]")}]";
            string dbPrefix = !string.IsNullOrEmpty(connInfo.Database)
                ? $"USE [{connInfo.Database.Replace("]", "]]")}]; "
                : string.Empty;

            if (obj.Kind == DatabaseObjectKind.Table)
            {
                string escapedLiteral = escapedFull.Replace("'", "''");
                string tableQuery = dbPrefix +
                    $"SELECT c.column_id, c.name AS column_name, TYPE_NAME(c.user_type_id) AS data_type, " +
                    $"c.max_length, c.precision, c.scale, c.is_nullable, c.is_identity, " +
                    $"OBJECT_DEFINITION(c.default_object_id) AS default_def " +
                    $"FROM sys.columns c " +
                    $"WHERE c.object_id = OBJECT_ID(N'{escapedLiteral}') " +
                    $"ORDER BY c.column_id; " +
                    $"SELECT i.name AS index_name, i.type_desc, i.is_primary_key, i.is_unique, " +
                    $"ISNULL(ds.name, N'PRIMARY') AS filegroup_name, " +
                    $"c.name AS column_name, ic.is_descending_key, ic.is_included_column, ic.key_ordinal, ic.index_column_id " +
                    $"FROM sys.indexes i " +
                    $"INNER JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id " +
                    $"INNER JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id " +
                    $"LEFT JOIN sys.data_spaces ds ON ds.data_space_id = i.data_space_id " +
                    $"WHERE i.object_id = OBJECT_ID(N'{escapedLiteral}') AND i.index_id > 0 AND i.is_hypothetical = 0 " +
                    $"ORDER BY i.is_primary_key DESC, i.index_id, ic.is_included_column, ic.key_ordinal, ic.index_column_id;";

                var ds = ExecuteQueryDataSet(connInfo, tableQuery, out string err);
                if (ds == null || ds.Tables.Count == 0)
                {
                    return new ObjectPreviewResult
                    {
                        Success = false,
                        ErrorMessage = string.IsNullOrEmpty(err) ? "Không thể truy vấn cấu trúc bảng." : err
                    };
                }

                // Locate the column table (has column_name) and optional index table (has index_name)
                DataTable colTable = null;
                DataTable idxTable = null;
                foreach (DataTable dt in ds.Tables)
                {
                    if (dt.Columns.Contains("column_name") && dt.Columns.Contains("data_type"))
                        colTable = dt;
                    else if (dt.Columns.Contains("index_name"))
                        idxTable = dt;
                }

                if (colTable == null || colTable.Rows.Count == 0)
                {
                    return new ObjectPreviewResult
                    {
                        Success = false,
                        ErrorMessage = $"Không tìm thấy cột nào cho {escapedFull} (có thể bảng đã bị xóa hoặc đổi tên)."
                    };
                }

                var sb = new StringBuilder();
                sb.AppendLine($"CREATE TABLE {escapedFull}");
                sb.AppendLine("(");

                for (int i = 0; i < colTable.Rows.Count; i++)
                {
                    DataRow r = colTable.Rows[i];
                    string colName = r["column_name"].ToString();
                    string dataType = r["data_type"].ToString();
                    int maxLen = Convert.ToInt32(r["max_length"]);
                    int prec = Convert.ToInt32(r["precision"]);
                    int scale = Convert.ToInt32(r["scale"]);
                    bool isNullable = Convert.ToBoolean(r["is_nullable"]);
                    bool isIdentity = Convert.ToBoolean(r["is_identity"]);
                    string defaultDef = r["default_def"] == DBNull.Value ? null : r["default_def"].ToString();

                    string formattedType = FormatSqlDataType(dataType, maxLen, prec, scale);
                    string line = $"    [{colName}] {formattedType}";
                    if (isIdentity)
                        line += " IDENTITY(1,1)";
                    line += isNullable ? " NULL" : " NOT NULL";
                    if (!string.IsNullOrWhiteSpace(defaultDef))
                        line += $" DEFAULT {defaultDef}";

                    sb.AppendLine(i < colTable.Rows.Count - 1 ? line + "," : line);
                }
                sb.AppendLine(")");

                var pkCols = new List<string>();
                int indexCount = 0;

                if (idxTable != null && idxTable.Rows.Count > 0)
                {
                    // Group index rows by index_name preserving order
                    var indexOrder = new List<string>();
                    var indexGroups = new Dictionary<string, List<DataRow>>(StringComparer.OrdinalIgnoreCase);
                    foreach (DataRow r in idxTable.Rows)
                    {
                        string idxName = r["index_name"]?.ToString();
                        if (string.IsNullOrEmpty(idxName))
                            continue;
                        if (!indexGroups.TryGetValue(idxName, out var list))
                        {
                            list = new List<DataRow>();
                            indexGroups[idxName] = list;
                            indexOrder.Add(idxName);
                        }
                        list.Add(r);
                    }

                    foreach (string idxName in indexOrder)
                    {
                        var rows = indexGroups[idxName];
                        var first = rows[0];
                        bool isPk = Convert.ToBoolean(first["is_primary_key"]);
                        bool isUnique = Convert.ToBoolean(first["is_unique"]);
                        string typeDesc = first["type_desc"]?.ToString() ?? "NONCLUSTERED";
                        string fg = first["filegroup_name"]?.ToString() ?? "PRIMARY";

                        var keyCols = new List<string>();
                        var includeCols = new List<string>();
                        foreach (var r in rows)
                        {
                            string cName = r["column_name"].ToString();
                            bool isIncluded = Convert.ToBoolean(r["is_included_column"]);
                            bool isDesc = Convert.ToBoolean(r["is_descending_key"]);
                            if (isIncluded)
                            {
                                includeCols.Add($"[{cName}]");
                            }
                            else
                            {
                                keyCols.Add(isDesc ? $"[{cName}] DESC" : $"[{cName}]");
                                if (isPk) pkCols.Add($"[{cName}]");
                            }
                        }

                        if (isPk)
                        {
                            sb.AppendLine("GO");
                            sb.AppendLine($"ALTER TABLE {escapedFull} ADD CONSTRAINT [{idxName}] PRIMARY KEY {typeDesc} ({string.Join(", ", keyCols)}) ON [{fg}]");
                            sb.AppendLine("GO");
                        }
                        else
                        {
                            indexCount++;
                            string uniqueKeyword = isUnique ? "UNIQUE " : string.Empty;
                            string includePart = includeCols.Count > 0 ? $" INCLUDE ({string.Join(", ", includeCols)})" : string.Empty;
                            sb.AppendLine($"CREATE {uniqueKeyword}{typeDesc} INDEX [{idxName}] ON {escapedFull} ({string.Join(", ", keyCols)}){includePart} ON [{fg}]");
                        }
                    }
                }

                string summary = $"{colTable.Rows.Count} columns" +
                    (pkCols.Count > 0 ? $" • PK: {string.Join(", ", pkCols)}" : "") +
                    (indexCount > 0 ? $" • {indexCount} indexes" : "");
                obj.CachedDefinition = sb.ToString().TrimEnd();
                obj.CachedSummary = summary;
                obj.DefinitionFetchedAt = DateTime.Now;

                return new ObjectPreviewResult
                {
                    Success = true,
                    Definition = obj.CachedDefinition,
                    Summary = obj.CachedSummary,
                    FromCache = false,
                    FetchedAt = obj.DefinitionFetchedAt
                };
            }
            else
            {
                string defQuery = dbPrefix +
                    $"SELECT OBJECT_DEFINITION(OBJECT_ID(N'{escapedFull.Replace("'", "''")}')) AS definition;";

                var ds = ExecuteQueryDataSet(connInfo, defQuery, out string err);
                if (ds == null || ds.Tables.Count == 0)
                {
                    return new ObjectPreviewResult
                    {
                        Success = false,
                        ErrorMessage = string.IsNullOrEmpty(err) ? "Không thể truy vấn định nghĩa đối tượng." : err
                    };
                }

                DataTable defTable = ds.Tables[ds.Tables.Count - 1];
                string defText = defTable.Rows.Count > 0 && defTable.Rows[0][0] != DBNull.Value
                    ? defTable.Rows[0][0].ToString().Trim()
                    : null;

                if (string.IsNullOrEmpty(defText))
                {
                    defText = $"-- Định nghĩa của {escapedFull} không khả dụng (có thể đối tượng bị mã hóa WITH ENCRYPTION hoặc là đối tượng hệ thống).";
                }

                string dbLabel = string.IsNullOrEmpty(connInfo.Database) ? "Active DB" : connInfo.Database;
                string summary = $"{obj.TypeDisplayName} • {dbLabel}";
                obj.CachedDefinition = defText;
                obj.CachedSummary = summary;
                obj.DefinitionFetchedAt = DateTime.Now;

                return new ObjectPreviewResult
                {
                    Success = true,
                    Definition = obj.CachedDefinition,
                    Summary = obj.CachedSummary,
                    FromCache = false,
                    FetchedAt = obj.DefinitionFetchedAt
                };
            }
        }

        private static string FormatSqlDataType(string dataType, int maxLength, int precision, int scale)
        {
            string t = (dataType ?? string.Empty).ToUpperInvariant();
            switch (t)
            {
                case "NVARCHAR":
                case "NCHAR":
                    return maxLength == -1 ? $"{t}(MAX)" : $"{t}({maxLength / 2})";
                case "VARCHAR":
                case "CHAR":
                case "VARBINARY":
                case "BINARY":
                    return maxLength == -1 ? $"{t}(MAX)" : $"{t}({maxLength})";
                case "DECIMAL":
                case "NUMERIC":
                    return $"{t}({precision}, {scale})";
                case "DATETIME2":
                case "DATETIMEOFFSET":
                case "TIME":
                    return $"{t}({scale})";
                default:
                    return t;
            }
        }

        private DataSet ExecuteQueryDataSet(ConnectionContextInfo connInfo, string sql, out string errorMessage)
        {
            errorMessage = null;

            // Strategy 1: SMO ServerConnection
            if (connInfo.ServerConnection != null)
            {
                try
                {
                    var serverConn = connInfo.ServerConnection;
                    var isOpenProp = serverConn.GetType().GetProperty("IsOpen", BindingFlags.Public | BindingFlags.Instance);
                    bool isOpen = isOpenProp != null && (bool)isOpenProp.GetValue(serverConn);
                    if (!isOpen)
                    {
                        serverConn.GetType().GetMethod("Connect", Type.EmptyTypes)?.Invoke(serverConn, null);
                    }

                    var execMethod = serverConn.GetType().GetMethod("ExecuteWithResults", new[] { typeof(string) });
                    if (execMethod != null)
                    {
                        var ds = execMethod.Invoke(serverConn, new object[] { sql }) as DataSet;
                        if (ds != null && ds.Tables.Count > 0)
                            return ds;
                    }
                }
                catch (Exception ex)
                {
                    errorMessage = ex.InnerException?.Message ?? ex.Message;
                }
            }

            // Strategy 2: Active IDbConnection
            if (connInfo.ActiveConnection != null)
            {
                try
                {
                    if (connInfo.ActiveConnection.State != ConnectionState.Open)
                        connInfo.ActiveConnection.Open();

                    return ReadDataSetFromConnection(connInfo.ActiveConnection, sql);
                }
                catch (Exception ex)
                {
                    errorMessage = ex.Message;
                }
            }

            // Strategy 3: Microsoft.Data.SqlClient
            if (!string.IsNullOrEmpty(connInfo.ConnectionString))
            {
                Type mdsConnType = GetMicrosoftDataSqlClientConnectionType();
                if (mdsConnType != null)
                {
                    try
                    {
                        using (var mdsConn = (IDbConnection)Activator.CreateInstance(mdsConnType, connInfo.ConnectionString))
                        {
                            mdsConn.Open();
                            return ReadDataSetFromConnection(mdsConn, sql);
                        }
                    }
                    catch (Exception ex)
                    {
                        errorMessage = ex.Message;
                    }
                }

                // Strategy 4: System.Data.SqlClient
                try
                {
                    using (var sqlConn = new System.Data.SqlClient.SqlConnection(connInfo.ConnectionString))
                    {
                        sqlConn.Open();
                        return ReadDataSetFromConnection(sqlConn, sql);
                    }
                }
                catch (Exception ex)
                {
                    errorMessage = ex.Message;
                }
            }

            return null;
        }

        private static DataSet ReadDataSetFromConnection(IDbConnection conn, string sql)
        {
            var ds = new DataSet();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = sql;
                cmd.CommandTimeout = 15;
                using (var reader = cmd.ExecuteReader())
                {
                    do
                    {
                        var dt = new DataTable();
                        dt.Load(reader);
                        ds.Tables.Add(dt);
                    } while (!reader.IsClosed && reader.NextResult());
                }
            }
            return ds;
        }

        /// <summary>
        /// Multi-layer resolver to extract active connection and database from SSMS.
        /// Layer 0: EnvDTE ActiveWindow Caption (extracts active tab's SERVER and Database dynamically)
        /// Layer 1: ISqlEditorService (SSqlEditorService)
        /// Layer 2: ServiceCache.ScriptFactory.CurrentlyActiveWndConnectionInfo & UIConnectionInfoUtil
        /// </summary>
        public ConnectionContextInfo ResolveActiveConnectionInfo()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var result = new ConnectionContextInfo();

            // Layer 0: Extract active editor tab caption via EnvDTE.DTE
            // SSMS query tab titles dynamically update on database change dropdown:
            // "SQLQuery1.sql - SERVER.Database (User (spid))"
            string captionServer = null;
            string captionDatabase = null;
            try
            {
                var dte = Package.GetGlobalService(typeof(EnvDTE.DTE)) as EnvDTE.DTE;
                if (dte?.ActiveWindow != null)
                {
                    string caption = dte.ActiveWindow.Caption;
                    TryParseCaption(caption, out captionServer, out captionDatabase);
                }
            }
            catch { }

            if (!string.IsNullOrEmpty(captionServer))
            {
                result.Server = captionServer;
            }
            if (!string.IsNullOrEmpty(captionDatabase))
            {
                result.Database = captionDatabase;
            }

            // Layer 1: Query ISqlEditorService (SSqlEditorService)
            try
            {
                Type ssqlEditorType = null;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (asm.GetName().Name.StartsWith("Microsoft.SqlServer.Management.SqlStudio", StringComparison.OrdinalIgnoreCase) ||
                        asm.GetName().Name.StartsWith("SQLEditors", StringComparison.OrdinalIgnoreCase))
                    {
                        ssqlEditorType = asm.GetType("Microsoft.SqlServer.Management.UI.VSIntegration.SSqlEditorService");
                        if (ssqlEditorType != null)
                            break;
                    }
                }

                object editorService = null;
                if (ssqlEditorType != null)
                {
                    editorService = Package.GetGlobalService(ssqlEditorType);
                }

                if (editorService == null)
                {
                    var oleSp = Package.GetGlobalService(typeof(Microsoft.VisualStudio.OLE.Interop.IServiceProvider)) as Microsoft.VisualStudio.OLE.Interop.IServiceProvider;
                    if (oleSp != null)
                    {
                        Guid sid = new Guid("72bb0b14-2d2b-454a-b0ac-1890c2994a22");
                        Guid iid = new Guid("00000000-0000-0000-C000-000000000046");
                        IntPtr pUnk;
                        if (oleSp.QueryService(ref sid, ref iid, out pUnk) == 0 && pUnk != IntPtr.Zero)
                        {
                            try
                            {
                                editorService = Marshal.GetObjectForIUnknown(pUnk);
                            }
                            finally
                            {
                                Marshal.Release(pUnk);
                            }
                        }
                    }
                }

                if (editorService != null)
                {
                    MethodInfo getCurrentConnMethod = null;
                    foreach (var iface in editorService.GetType().GetInterfaces())
                    {
                        if (iface.Name.Contains("ISqlEditorService"))
                        {
                            getCurrentConnMethod = iface.GetMethod("GetCurrentConnection");
                            if (getCurrentConnMethod != null) break;
                        }
                    }
                    if (getCurrentConnMethod == null)
                    {
                        foreach (var m in editorService.GetType().GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                        {
                            if (m.Name.EndsWith("GetCurrentConnection", StringComparison.OrdinalIgnoreCase) && m.GetParameters().Length == 0)
                            {
                                getCurrentConnMethod = m;
                                break;
                            }
                        }
                    }

                    if (getCurrentConnMethod != null)
                    {
                        var activeDbConn = getCurrentConnMethod.Invoke(editorService, null) as IDbConnection;
                        if (activeDbConn != null)
                        {
                            result.ActiveConnection = activeDbConn;
                            if (!string.IsNullOrEmpty(activeDbConn.Database))
                            {
                                result.Database = activeDbConn.Database;
                            }
                            if (!string.IsNullOrEmpty(activeDbConn.ConnectionString))
                            {
                                result.ConnectionString = activeDbConn.ConnectionString;
                            }
                        }
                    }
                }
            }
            catch
            {
                // Proceed
            }

            // Layer 2: ServiceCache.ScriptFactory.CurrentlyActiveWndConnectionInfo
            try
            {
                Type serviceCacheType = null;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    serviceCacheType = asm.GetType("Microsoft.SqlServer.Management.UI.VSIntegration.ServiceCache");
                    if (serviceCacheType != null)
                        break;
                }

                if (serviceCacheType != null)
                {
                    var sfProp = serviceCacheType.GetProperty("ScriptFactory", BindingFlags.Public | BindingFlags.Static);
                    var scriptFactory = sfProp?.GetValue(null);
                    if (scriptFactory != null)
                    {
                        var activeConnProp = scriptFactory.GetType().GetProperty("CurrentlyActiveWndConnectionInfo", BindingFlags.Public | BindingFlags.Instance);
                        var activeConn = activeConnProp?.GetValue(scriptFactory);
                        if (activeConn != null)
                        {
                            var activeDbProp = activeConn.GetType().GetProperty("Database", BindingFlags.Public | BindingFlags.Instance) ??
                                               activeConn.GetType().GetProperty("DatabaseName", BindingFlags.Public | BindingFlags.Instance) ??
                                               activeConn.GetType().GetProperty("CurrentDatabase", BindingFlags.Public | BindingFlags.Instance);
                            string activeConnDb = activeDbProp?.GetValue(activeConn) as string;
                            if (!string.IsNullOrEmpty(activeConnDb) && !string.Equals(activeConnDb, "<default>", StringComparison.OrdinalIgnoreCase))
                            {
                                if (string.IsNullOrEmpty(result.Database))
                                {
                                    result.Database = activeConnDb;
                                }
                            }

                            var uiConnProp = activeConn.GetType().GetProperty("UIConnectionInfo", BindingFlags.Public | BindingFlags.Instance);
                            var uiConn = uiConnProp?.GetValue(activeConn);
                            if (uiConn != null)
                            {
                                result.UIConnectionInfo = uiConn;

                                var serverProp = uiConn.GetType().GetProperty("ServerName", BindingFlags.Public | BindingFlags.Instance);
                                string server = serverProp?.GetValue(uiConn) as string;
                                if (!string.IsNullOrEmpty(server))
                                {
                                    result.Server = server;
                                }

                                if (string.IsNullOrEmpty(result.Database))
                                {
                                    Type uiConnUtilType = null;
                                    foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                                    {
                                        uiConnUtilType = asm.GetType("Microsoft.SqlServer.Management.UI.ConnectionDlg.UIConnectionInfoUtil");
                                        if (uiConnUtilType != null)
                                            break;
                                    }

                                    if (uiConnUtilType != null)
                                    {
                                        try
                                        {
                                            var getDbMethod = uiConnUtilType.GetMethod("GetDatabaseName", new[] { uiConn.GetType() });
                                            string dbName = getDbMethod?.Invoke(null, new object[] { uiConn }) as string;
                                            if (!string.IsNullOrEmpty(dbName) && !string.Equals(dbName, "<default>", StringComparison.OrdinalIgnoreCase))
                                            {
                                                result.Database = dbName;
                                            }
                                        }
                                        catch { }
                                    }

                                    if (string.IsNullOrEmpty(result.Database))
                                    {
                                        var advProp = uiConn.GetType().GetProperty("AdvancedOptions", BindingFlags.Public | BindingFlags.Instance);
                                        var advOptions = advProp?.GetValue(uiConn) as System.Collections.Specialized.NameValueCollection;
                                        string dbName = advOptions?["DATABASE"] ?? advOptions?["Initial Catalog"];
                                        if (!string.IsNullOrEmpty(dbName) && !string.Equals(dbName, "<default>", StringComparison.OrdinalIgnoreCase))
                                        {
                                            result.Database = dbName;
                                        }
                                    }
                                }

                                // Try to get SMO ServerConnection & Core Connection Info via UIConnectionInfoUtil
                                Type utilType = null;
                                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                                {
                                    utilType = asm.GetType("Microsoft.SqlServer.Management.UI.ConnectionDlg.UIConnectionInfoUtil");
                                    if (utilType != null)
                                        break;
                                }

                                if (utilType != null)
                                {
                                    try
                                    {
                                        var getCoreMethod = utilType.GetMethod("GetCoreConnectionInfo", new[] { uiConn.GetType() });
                                        var coreConnInfo = getCoreMethod?.Invoke(null, new object[] { uiConn });
                                        if (coreConnInfo != null)
                                        {
                                            var serverConnProp = coreConnInfo.GetType().GetProperty("ServerConnection", BindingFlags.Public | BindingFlags.Instance);
                                            var serverConn = serverConnProp?.GetValue(coreConnInfo);
                                            if (serverConn != null && result.ServerConnection == null)
                                            {
                                                result.ServerConnection = serverConn;
                                            }

                                            if (string.IsNullOrEmpty(result.Database))
                                            {
                                                var coreDbProp = coreConnInfo.GetType().GetProperty("DatabaseName", BindingFlags.Public | BindingFlags.Instance);
                                                string coreDb = coreDbProp?.GetValue(coreConnInfo) as string;
                                                if (!string.IsNullOrEmpty(coreDb) && !string.Equals(coreDb, "<default>", StringComparison.OrdinalIgnoreCase))
                                                {
                                                    result.Database = coreDb;
                                                }
                                            }

                                            try
                                            {
                                                var createConnMethod = coreConnInfo.GetType().GetMethod("CreateConnectionObject", Type.EmptyTypes);
                                                var createdDbConn = createConnMethod?.Invoke(coreConnInfo, null) as IDbConnection;
                                                if (createdDbConn != null && result.ActiveConnection == null)
                                                {
                                                    result.ActiveConnection = createdDbConn;
                                                }
                                            }
                                            catch { }
                                        }
                                    }
                                    catch { }
                                }

                                // Build connection string if not already set by ISqlEditorService
                                if (string.IsNullOrEmpty(result.ConnectionString) && !string.IsNullOrEmpty(result.Server))
                                {
                                    var authTypeProp = uiConn.GetType().GetProperty("AuthenticationType", BindingFlags.Public | BindingFlags.Instance);
                                    int authType = authTypeProp != null ? (int)authTypeProp.GetValue(uiConn) : 0;

                                    var userProp = uiConn.GetType().GetProperty("UserName", BindingFlags.Public | BindingFlags.Instance);
                                    string userName = userProp?.GetValue(uiConn) as string;

                                    string password = null;
                                    var passProp = uiConn.GetType().GetProperty("Password", BindingFlags.Public | BindingFlags.Instance);
                                    password = passProp?.GetValue(uiConn) as string;

                                    if (string.IsNullOrEmpty(password))
                                    {
                                        var inMemProp = uiConn.GetType().GetProperty("InMemoryPassword", BindingFlags.Public | BindingFlags.Instance);
                                        var secPass = inMemProp?.GetValue(uiConn) as SecureString;
                                        if (secPass != null && secPass.Length > 0)
                                        {
                                            IntPtr bstr = Marshal.SecureStringToBSTR(secPass);
                                            try
                                            {
                                                password = Marshal.PtrToStringBSTR(bstr);
                                            }
                                            finally
                                            {
                                                Marshal.ZeroFreeBSTR(bstr);
                                            }
                                        }
                                    }

                                    string dbSegment = !string.IsNullOrEmpty(result.Database) ? $"Database={result.Database};" : "";

                                    if (authType == 0) // Windows Authentication
                                    {
                                        result.ConnectionString = $"Data Source={result.Server};{dbSegment}Integrated Security=True;TrustServerCertificate=True;";
                                    }
                                    else if (authType == 1 && !string.IsNullOrEmpty(userName)) // SQL Server Authentication
                                    {
                                        string passPart = !string.IsNullOrEmpty(password) ? $"Password={password};" : "";
                                        result.ConnectionString = $"Data Source={result.Server};{dbSegment}User ID={userName};{passPart}TrustServerCertificate=True;";
                                    }
                                    else
                                    {
                                        result.ConnectionString = $"Data Source={result.Server};{dbSegment}TrustServerCertificate=True;";
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                // Fall back
            }

            // Fallback: If result.Database was still not resolved, use captionDatabase
            if (string.IsNullOrEmpty(result.Database) && !string.IsNullOrEmpty(captionDatabase))
            {
                result.Database = captionDatabase;
            }
            if (string.IsNullOrEmpty(result.Server) && !string.IsNullOrEmpty(captionServer))
            {
                result.Server = captionServer;
            }

            return result;
        }

        public static bool TryParseCaption(string caption, out string server, out string database)
        {
            server = null;
            database = null;
            if (string.IsNullOrWhiteSpace(caption))
                return false;

            string clean = caption.Trim();
            if (clean.EndsWith("*"))
            {
                clean = clean.Substring(0, clean.Length - 1).Trim();
            }

            int dashIdx = clean.LastIndexOf(" - ", StringComparison.Ordinal);
            if (dashIdx < 0)
                return false;

            string connPart = clean.Substring(dashIdx + 3).Trim();
            if (string.IsNullOrEmpty(connPart))
                return false;

            int parenIdx = connPart.IndexOf('(');
            if (parenIdx > 0)
            {
                connPart = connPart.Substring(0, parenIdx).Trim();
            }

            int lastDot = connPart.LastIndexOf('.');
            if (lastDot > 0 && lastDot < connPart.Length - 1)
            {
                server = connPart.Substring(0, lastDot).Trim();
                database = connPart.Substring(lastDot + 1).Trim().Trim('[', ']');
                return !string.IsNullOrEmpty(database);
            }

            return false;
        }

        private static void ShowStatus(string message)
        {
            _ = Task.Run(async () =>
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                try
                {
                    var statusBar = Package.GetGlobalService(typeof(SVsStatusbar)) as IVsStatusbar;
                    if (statusBar != null)
                    {
                        statusBar.IsFrozen(out int frozen);
                        if (frozen == 0)
                        {
                            statusBar.SetText(message);
                        }
                    }
                }
                catch { }
            });
        }
    }
}
