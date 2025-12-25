using System;
using System.Collections.Generic;
using SkiaSharp;

namespace RSImageProcessor.DataStructures
{
    /// <summary>
    /// 栅格瓦片 - 表示图像的一个分块
    /// </summary>
    public class RasterTile : IDisposable
    {
        /// <summary>
        /// 瓦片唯一标识
        /// </summary>
        public string TileId { get; }

        /// <summary>
        /// 瓦片级别 (金字塔层级)
        /// </summary>
        public int Level { get; }

        /// <summary>
        /// 列索引
        /// </summary>
        public int Column { get; }

        /// <summary>
        /// 行索引
        /// </summary>
        public int Row { get; }

        /// <summary>
        /// 瓦片边界
        /// </summary>
        public BoundingBox Bounds { get; }

        /// <summary>
        /// 瓦片图像数据
        /// </summary>
        public SKBitmap? Bitmap { get; set; }

        /// <summary>
        /// 瓦片宽度（像素）
        /// </summary>
        public int Width { get; }

        /// <summary>
        /// 瓦片高度（像素）
        /// </summary>
        public int Height { get; }

        /// <summary>
        /// 内存占用（字节）
        /// </summary>
        public long MemorySize => Bitmap?.ByteCount ?? 0;

        /// <summary>
        /// 是否已加载
        /// </summary>
        public bool IsLoaded => Bitmap != null;

        /// <summary>
        /// 最后访问时间
        /// </summary>
        public DateTime LastAccessTime { get; set; }

        private bool _disposed;

        public RasterTile(int level, int column, int row, BoundingBox bounds, int width = 256, int height = 256)
        {
            Level = level;
            Column = column;
            Row = row;
            Bounds = bounds;
            Width = width;
            Height = height;
            TileId = $"{level}_{column}_{row}";
            LastAccessTime = DateTime.Now;
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing)
                {
                    Bitmap?.Dispose();
                    Bitmap = null;
                }
                _disposed = true;
            }
        }

        ~RasterTile()
        {
            Dispose(false);
        }
    }

    /// <summary>
    /// LRU缓存节点
    /// </summary>
    internal class LRUNode<TKey, TValue>
    {
        public TKey Key { get; }
        public TValue Value { get; set; }
        public LRUNode<TKey, TValue>? Previous { get; set; }
        public LRUNode<TKey, TValue>? Next { get; set; }

        public LRUNode(TKey key, TValue value)
        {
            Key = key;
            Value = value;
        }
    }

    /// <summary>
    /// LRU缓存 - 最近最少使用缓存
    /// 用于管理栅格瓦片，自动淘汰最久未使用的瓦片
    /// </summary>
    /// <typeparam name="TKey">键类型</typeparam>
    /// <typeparam name="TValue">值类型</typeparam>
    public class LRUCache<TKey, TValue> where TKey : notnull
    {
        private readonly Dictionary<TKey, LRUNode<TKey, TValue>> _cache;
        private readonly int _capacity;
        private LRUNode<TKey, TValue>? _head;  // 最近使用
        private LRUNode<TKey, TValue>? _tail;  // 最久未使用

        /// <summary>
        /// 缓存容量
        /// </summary>
        public int Capacity => _capacity;

        /// <summary>
        /// 当前缓存数量
        /// </summary>
        public int Count => _cache.Count;

        /// <summary>
        /// 缓存命中次数
        /// </summary>
        public long HitCount { get; private set; }

        /// <summary>
        /// 缓存未命中次数
        /// </summary>
        public long MissCount { get; private set; }

        /// <summary>
        /// 缓存命中率
        /// </summary>
        public double HitRate => HitCount + MissCount == 0 ? 0 : (double)HitCount / (HitCount + MissCount);

        /// <summary>
        /// 项目被淘汰时触发
        /// </summary>
        public event Action<TKey, TValue>? OnItemEvicted;

        public LRUCache(int capacity)
        {
            if (capacity <= 0)
                throw new ArgumentException("Capacity must be positive", nameof(capacity));

            _capacity = capacity;
            _cache = new Dictionary<TKey, LRUNode<TKey, TValue>>(capacity);
        }

        /// <summary>
        /// 获取缓存项
        /// </summary>
        public bool TryGet(TKey key, out TValue? value)
        {
            if (_cache.TryGetValue(key, out var node))
            {
                // 移动到头部（最近使用）
                MoveToHead(node);
                value = node.Value;
                HitCount++;
                return true;
            }

            value = default;
            MissCount++;
            return false;
        }

        /// <summary>
        /// 添加或更新缓存项
        /// </summary>
        public void Put(TKey key, TValue value)
        {
            if (_cache.TryGetValue(key, out var existingNode))
            {
                // 更新现有项
                existingNode.Value = value;
                MoveToHead(existingNode);
            }
            else
            {
                // 添加新项
                var newNode = new LRUNode<TKey, TValue>(key, value);

                if (_cache.Count >= _capacity)
                {
                    // 淘汰最久未使用的项
                    EvictLRU();
                }

                AddToHead(newNode);
                _cache[key] = newNode;
            }
        }

        /// <summary>
        /// 检查是否包含键
        /// </summary>
        public bool Contains(TKey key)
        {
            return _cache.ContainsKey(key);
        }

        /// <summary>
        /// 移除指定项
        /// </summary>
        public bool Remove(TKey key)
        {
            if (_cache.TryGetValue(key, out var node))
            {
                RemoveNode(node);
                _cache.Remove(key);
                return true;
            }
            return false;
        }

        /// <summary>
        /// 清空缓存
        /// </summary>
        public void Clear()
        {
            foreach (var kvp in _cache)
            {
                OnItemEvicted?.Invoke(kvp.Key, kvp.Value.Value);
            }
            _cache.Clear();
            _head = null;
            _tail = null;
        }

        /// <summary>
        /// 获取所有缓存的键
        /// </summary>
        public IEnumerable<TKey> Keys => _cache.Keys;

        /// <summary>
        /// 获取所有缓存的值（按最近使用顺序）
        /// </summary>
        public IEnumerable<TValue> Values
        {
            get
            {
                var current = _head;
                while (current != null)
                {
                    yield return current.Value;
                    current = current.Next;
                }
            }
        }

        private void AddToHead(LRUNode<TKey, TValue> node)
        {
            node.Previous = null;
            node.Next = _head;

            if (_head != null)
                _head.Previous = node;

            _head = node;

            if (_tail == null)
                _tail = node;
        }

        private void RemoveNode(LRUNode<TKey, TValue> node)
        {
            if (node.Previous != null)
                node.Previous.Next = node.Next;
            else
                _head = node.Next;

            if (node.Next != null)
                node.Next.Previous = node.Previous;
            else
                _tail = node.Previous;
        }

        private void MoveToHead(LRUNode<TKey, TValue> node)
        {
            if (node == _head)
                return;

            RemoveNode(node);
            AddToHead(node);
        }

        private void EvictLRU()
        {
            if (_tail == null)
                return;

            var evictedNode = _tail;
            RemoveNode(_tail);
            _cache.Remove(evictedNode.Key);
            OnItemEvicted?.Invoke(evictedNode.Key, evictedNode.Value);
        }
    }

    /// <summary>
    /// 栅格瓦片缓存 - 专门用于管理遥感图像瓦片
    /// 支持基于内存大小的淘汰策略
    /// </summary>
    public class RasterTileCache : IDisposable
    {
        private readonly Dictionary<string, RasterTile> _tiles;
        private readonly LinkedList<string> _accessOrder;  // LRU顺序
        private readonly object _lock = new();
        private readonly long _maxMemoryBytes;
        private long _currentMemoryBytes;
        private bool _disposed;

        /// <summary>
        /// 最大内存限制（字节）
        /// </summary>
        public long MaxMemoryBytes => _maxMemoryBytes;

        /// <summary>
        /// 当前内存使用（字节）
        /// </summary>
        public long CurrentMemoryBytes => _currentMemoryBytes;

        /// <summary>
        /// 内存使用率
        /// </summary>
        public double MemoryUsage => (double)_currentMemoryBytes / _maxMemoryBytes;

        /// <summary>
        /// 缓存瓦片数量
        /// </summary>
        public int TileCount => _tiles.Count;

        /// <summary>
        /// 瓦片被淘汰时触发
        /// </summary>
        public event Action<RasterTile>? OnTileEvicted;

        /// <summary>
        /// 创建瓦片缓存
        /// </summary>
        /// <param name="maxMemoryMB">最大内存限制（MB）</param>
        public RasterTileCache(int maxMemoryMB = 512)
        {
            _maxMemoryBytes = maxMemoryMB * 1024L * 1024L;
            _tiles = new Dictionary<string, RasterTile>();
            _accessOrder = new LinkedList<string>();
        }

        /// <summary>
        /// 获取瓦片
        /// </summary>
        public RasterTile? GetTile(string tileId)
        {
            lock (_lock)
            {
                if (_tiles.TryGetValue(tileId, out var tile))
                {
                    // 更新访问顺序
                    _accessOrder.Remove(tileId);
                    _accessOrder.AddFirst(tileId);
                    tile.LastAccessTime = DateTime.Now;
                    return tile;
                }
                return null;
            }
        }

        /// <summary>
        /// 获取或创建瓦片
        /// </summary>
        public RasterTile GetOrCreateTile(int level, int column, int row, BoundingBox bounds)
        {
            string tileId = $"{level}_{column}_{row}";
            
            lock (_lock)
            {
                if (_tiles.TryGetValue(tileId, out var existingTile))
                {
                    _accessOrder.Remove(tileId);
                    _accessOrder.AddFirst(tileId);
                    existingTile.LastAccessTime = DateTime.Now;
                    return existingTile;
                }

                var newTile = new RasterTile(level, column, row, bounds);
                AddTileInternal(newTile);
                return newTile;
            }
        }

        /// <summary>
        /// 添加瓦片到缓存
        /// </summary>
        public void AddTile(RasterTile tile)
        {
            lock (_lock)
            {
                AddTileInternal(tile);
            }
        }

        private void AddTileInternal(RasterTile tile)
        {
            // 如果已存在，先移除
            if (_tiles.ContainsKey(tile.TileId))
            {
                RemoveTileInternal(tile.TileId);
            }

            // 检查是否需要淘汰
            while (_currentMemoryBytes + tile.MemorySize > _maxMemoryBytes && _accessOrder.Count > 0)
            {
                var lruTileId = _accessOrder.Last?.Value;
                if (lruTileId != null)
                {
                    RemoveTileInternal(lruTileId);
                }
            }

            _tiles[tile.TileId] = tile;
            _accessOrder.AddFirst(tile.TileId);
            _currentMemoryBytes += tile.MemorySize;
        }

        /// <summary>
        /// 移除瓦片
        /// </summary>
        public bool RemoveTile(string tileId)
        {
            lock (_lock)
            {
                return RemoveTileInternal(tileId);
            }
        }

        private bool RemoveTileInternal(string tileId)
        {
            if (_tiles.TryGetValue(tileId, out var tile))
            {
                _currentMemoryBytes -= tile.MemorySize;
                _tiles.Remove(tileId);
                _accessOrder.Remove(tileId);
                OnTileEvicted?.Invoke(tile);
                tile.Dispose();
                return true;
            }
            return false;
        }

        /// <summary>
        /// 清空缓存
        /// </summary>
        public void Clear()
        {
            lock (_lock)
            {
                foreach (var tile in _tiles.Values)
                {
                    OnTileEvicted?.Invoke(tile);
                    tile.Dispose();
                }
                _tiles.Clear();
                _accessOrder.Clear();
                _currentMemoryBytes = 0;
            }
        }

        /// <summary>
        /// 更新瓦片内存占用
        /// </summary>
        public void UpdateTileMemory(string tileId, long newSize)
        {
            lock (_lock)
            {
                if (_tiles.TryGetValue(tileId, out var tile))
                {
                    _currentMemoryBytes = _currentMemoryBytes - tile.MemorySize + newSize;
                }
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing)
                {
                    Clear();
                }
                _disposed = true;
            }
        }

        ~RasterTileCache()
        {
            Dispose(false);
        }
    }
}
