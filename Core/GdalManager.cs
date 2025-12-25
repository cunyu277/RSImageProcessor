using System;
using System.IO;
using System.Text;
using OSGeo.GDAL;
using OSGeo.OSR;

namespace RSImageProcessor.Core
{
    public static class GdalManager
    {
        private static bool _isInitialized = false;
        private static readonly object _lock = new();
        private static string? _initError = null;

        public static string Version
        {
            get
            {
                try { return Gdal.VersionInfo("VERSION_NUM"); }
                catch { return "Unknown"; }
            }
        }

        public static bool IsInitialized => _isInitialized;
        public static string? InitializationError => _initError;

        public static void Initialize()
        {
            if (_isInitialized) return;

            lock (_lock)
            {
                if (_isInitialized) return;

                try
                {
                    // Use MaxRev to configure GDAL
                    MaxRev.Gdal.Core.GdalBase.ConfigureAll();

                    // Register all drivers
                    Gdal.AllRegister();

                    // Configure GDAL options
                    Gdal.SetCacheMax(512 * 1024 * 1024);
                    Gdal.UseExceptions();
                    Gdal.SetConfigOption("GDAL_FILENAME_IS_UTF8", "YES");
                    Gdal.SetConfigOption("GDAL_NUM_THREADS", "ALL_CPUS");

                    _isInitialized = true;
                    _initError = null;
                }
                catch (Exception ex)
                {
                    _initError = ex.Message;
                    if (ex.InnerException != null)
                        _initError += " -> " + ex.InnerException.Message;
                    throw;
                }
            }
        }

        public static string GetDiagnosticInfo()
        {
            var sb = new StringBuilder();
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;

            sb.AppendLine("=== GDAL Diagnostic Info ===");
            sb.AppendLine($"Base Directory: {baseDir}");
            sb.AppendLine($"Is Initialized: {_isInitialized}");
            sb.AppendLine($"Init Error: {_initError ?? "None"}");
            sb.AppendLine();
            sb.AppendLine($"GDAL_DATA: {Environment.GetEnvironmentVariable("GDAL_DATA") ?? "Not set"}");
            sb.AppendLine($"PROJ_LIB: {Environment.GetEnvironmentVariable("PROJ_LIB") ?? "Not set"}");
            sb.AppendLine($"PATH contains baseDir: {(Environment.GetEnvironmentVariable("PATH")?.Contains(baseDir) == true ? "Yes" : "No")}");
            sb.AppendLine();

            sb.AppendLine("Critical DLL Files:");
            string[] dlls = { "gdal_wrap.dll", "gdal.dll", "proj.dll", "geos_c.dll",
                              "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll" };
            foreach (var dll in dlls)
            {
                string path = Path.Combine(baseDir, dll);
                string sysPath = Path.Combine(Environment.SystemDirectory, dll);
                if (File.Exists(path))
                    sb.AppendLine($"  [OK] {dll}");
                else if (File.Exists(sysPath))
                    sb.AppendLine($"  [OK] {dll} (System32)");
                else
                    sb.AppendLine($"  [MISSING] {dll}");
            }

            return sb.ToString();
        }

        public static void EnsureInitialized()
        {
            if (!_isInitialized) Initialize();
        }

        public static void Cleanup()
        {
            if (_isInitialized)
            {
                try { Gdal.GDALDestroyDriverManager(); } catch { }
                _isInitialized = false;
            }
        }

        public static string[] GetDriverList()
        {
            EnsureInitialized();
            int count = Gdal.GetDriverCount();
            string[] drivers = new string[count];
            for (int i = 0; i < count; i++)
            {
                using var driver = Gdal.GetDriver(i);
                drivers[i] = driver.ShortName;
            }
            return drivers;
        }

        public static bool IsFormatSupported(string filePath)
        {
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            return ext switch
            {
                ".tif" or ".tiff" or ".img" or ".hdf" or ".nc" or
                ".jp2" or ".png" or ".jpg" or ".jpeg" or ".bmp" or
                // ENVI格式支持
                ".dat" or ".bsq" or ".bil" or ".bip" or ".raw" => true,
                _ => false
            };
        }

        /// <summary>
        /// 检查ENVI头文件是否存在
        /// </summary>
        public static string? FindEnviHeaderFile(string dataFilePath)
        {
            var dir = Path.GetDirectoryName(dataFilePath) ?? "";
            var baseName = Path.GetFileNameWithoutExtension(dataFilePath);
            var ext = Path.GetExtension(dataFilePath);

            string[] possibleHeaders = 
            {
                Path.Combine(dir, baseName + ".hdr"),
                Path.Combine(dir, baseName + ext + ".hdr"),
                Path.Combine(dir, baseName + ".HDR"),
                Path.Combine(dir, baseName + ext + ".HDR"),
            };

            foreach (var hdrPath in possibleHeaders)
            {
                if (File.Exists(hdrPath))
                    return hdrPath;
            }
            return null;
        }

        /// <summary>
        /// 检查是否为ENVI格式文件
        /// </summary>
        public static bool IsEnviFormat(string filePath)
        {
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            return ext is ".dat" or ".bsq" or ".bil" or ".bip" or ".raw";
        }

        public static SpatialReference CreateSpatialReference(string definition)
        {
            EnsureInitialized();
            var srs = new SpatialReference("");

            if (definition.StartsWith("EPSG:", StringComparison.OrdinalIgnoreCase))
                srs.ImportFromEPSG(int.Parse(definition[5..]));
            else if (int.TryParse(definition, out int code))
                srs.ImportFromEPSG(code);
            else if (definition.StartsWith("PROJCS") || definition.StartsWith("GEOGCS"))
            {
                string wkt = definition;
                srs.ImportFromWkt(ref wkt);
            }

            return srs;
        }
    }
}