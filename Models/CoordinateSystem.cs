using System;

namespace RSImageProcessor.Models
{
    /// <summary>
    /// 坐标系类型
    /// </summary>
    public enum CoordinateSystemType
    {
        Unknown,
        Geographic,   // 地理坐标系（经纬度）
        Projected     // 投影坐标系（平面坐标）
    }

    /// <summary>
    /// 坐标系信息
    /// </summary>
    public class CoordinateSystem
    {
        /// <summary>
        /// WKT格式的坐标系定义
        /// </summary>
        public string WKT { get; set; } = string.Empty;

        /// <summary>
        /// EPSG代码
        /// </summary>
        public int? EPSG { get; set; }

        /// <summary>
        /// 坐标系名称
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// 坐标系类型
        /// </summary>
        public CoordinateSystemType Type { get; set; } = CoordinateSystemType.Unknown;

        /// <summary>
        /// 投影名称（仅投影坐标系）
        /// </summary>
        public string? ProjectionName { get; set; }

        /// <summary>
        /// 基准面名称
        /// </summary>
        public string? DatumName { get; set; }

        /// <summary>
        /// 椭球体名称
        /// </summary>
        public string? SpheroidName { get; set; }

        /// <summary>
        /// 单位名称
        /// </summary>
        public string UnitName { get; set; } = "meter";

        /// <summary>
        /// 单位转换因子（到米）
        /// </summary>
        public double UnitToMeter { get; set; } = 1.0;

        /// <summary>
        /// 是否有效
        /// </summary>
        public bool IsValid => !string.IsNullOrEmpty(WKT) || EPSG.HasValue;

        /// <summary>
        /// 是否为地理坐标系
        /// </summary>
        public bool IsGeographic => Type == CoordinateSystemType.Geographic;

        /// <summary>
        /// 是否为投影坐标系
        /// </summary>
        public bool IsProjected => Type == CoordinateSystemType.Projected;

        /// <summary>
        /// 常用坐标系 - WGS84
        /// </summary>
        public static CoordinateSystem WGS84 => new()
        {
            EPSG = 4326,
            Name = "WGS 84",
            Type = CoordinateSystemType.Geographic,
            DatumName = "WGS_1984",
            SpheroidName = "WGS 84",
            UnitName = "degree",
            UnitToMeter = 111319.49079327358,  // 赤道处1度约等于111km
            WKT = @"GEOGCS[""WGS 84"",DATUM[""WGS_1984"",SPHEROID[""WGS 84"",6378137,298.257223563]],PRIMEM[""Greenwich"",0],UNIT[""degree"",0.0174532925199433]]"
        };

        /// <summary>
        /// 常用坐标系 - WGS84 UTM Zone 50N
        /// </summary>
        public static CoordinateSystem UTM50N => new()
        {
            EPSG = 32650,
            Name = "WGS 84 / UTM zone 50N",
            Type = CoordinateSystemType.Projected,
            ProjectionName = "Transverse Mercator",
            DatumName = "WGS_1984",
            SpheroidName = "WGS 84",
            UnitName = "meter",
            UnitToMeter = 1.0,
            WKT = @"PROJCS[""WGS 84 / UTM zone 50N"",GEOGCS[""WGS 84"",DATUM[""WGS_1984"",SPHEROID[""WGS 84"",6378137,298.257223563]],PRIMEM[""Greenwich"",0],UNIT[""degree"",0.0174532925199433]],PROJECTION[""Transverse_Mercator""],PARAMETER[""latitude_of_origin"",0],PARAMETER[""central_meridian"",117],PARAMETER[""scale_factor"",0.9996],PARAMETER[""false_easting"",500000],PARAMETER[""false_northing"",0],UNIT[""metre"",1]]"
        };

        /// <summary>
        /// 常用坐标系 - CGCS2000
        /// </summary>
        public static CoordinateSystem CGCS2000 => new()
        {
            EPSG = 4490,
            Name = "China Geodetic Coordinate System 2000",
            Type = CoordinateSystemType.Geographic,
            DatumName = "China_2000",
            SpheroidName = "CGCS2000",
            UnitName = "degree",
            UnitToMeter = 111319.49079327358,
            WKT = @"GEOGCS[""China Geodetic Coordinate System 2000"",DATUM[""China_2000"",SPHEROID[""CGCS2000"",6378137,298.257222101]],PRIMEM[""Greenwich"",0],UNIT[""degree"",0.0174532925199433]]"
        };

        /// <summary>
        /// 从EPSG代码创建
        /// </summary>
        public static CoordinateSystem FromEPSG(int epsgCode)
        {
            return epsgCode switch
            {
                4326 => WGS84,
                32650 => UTM50N,
                4490 => CGCS2000,
                _ => new CoordinateSystem { EPSG = epsgCode, Name = $"EPSG:{epsgCode}" }
            };
        }

        /// <summary>
        /// 解析EPSG代码字符串
        /// </summary>
        public static CoordinateSystem FromEPSGString(string epsgString)
        {
            if (string.IsNullOrEmpty(epsgString))
                return new CoordinateSystem();

            if (epsgString.StartsWith("EPSG:", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(epsgString[5..], out int code))
                    return FromEPSG(code);
            }

            if (int.TryParse(epsgString, out int epsgCode))
                return FromEPSG(epsgCode);

            return new CoordinateSystem { WKT = epsgString };
        }

        /// <summary>
        /// 获取EPSG字符串
        /// </summary>
        public string ToEPSGString()
        {
            return EPSG.HasValue ? $"EPSG:{EPSG}" : string.Empty;
        }

        public override string ToString()
        {
            if (EPSG.HasValue)
                return $"{Name} (EPSG:{EPSG})";
            if (!string.IsNullOrEmpty(Name))
                return Name;
            if (!string.IsNullOrEmpty(WKT) && WKT.Length > 50)
                return WKT[..50] + "...";
            return "Unknown CRS";
        }

        /// <summary>
        /// 判断两个坐标系是否相同
        /// </summary>
        public bool Equals(CoordinateSystem? other)
        {
            if (other == null) return false;
            
            // 优先比较EPSG代码
            if (EPSG.HasValue && other.EPSG.HasValue)
                return EPSG.Value == other.EPSG.Value;
            
            // 其次比较WKT
            if (!string.IsNullOrEmpty(WKT) && !string.IsNullOrEmpty(other.WKT))
                return string.Equals(WKT, other.WKT, StringComparison.OrdinalIgnoreCase);
            
            return false;
        }

        public override bool Equals(object? obj)
        {
            return obj is CoordinateSystem crs && Equals(crs);
        }

        public override int GetHashCode()
        {
            return EPSG.GetHashCode() ^ WKT.GetHashCode();
        }
    }
}
