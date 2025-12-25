using System;
using System.Collections.Generic;

namespace RSImageProcessor.DataStructures
{
    /// <summary>
    /// 四叉树节点 - 用于遥感图像的空间索引
    /// 支持快速的空间查询，适用于大尺寸图像的瓦片管理
    /// </summary>
    /// <typeparam name="T">存储的数据类型</typeparam>
    public class QuadTreeNode<T> where T : class
    {
        private const int MaxItemsPerNode = 4;
        private const int MaxDepth = 10;

        private readonly BoundingBox _bounds;
        private readonly int _depth;
        private readonly List<QuadTreeItem<T>> _items;
        private QuadTreeNode<T>[]? _children;

        /// <summary>
        /// 节点边界
        /// </summary>
        public BoundingBox Bounds => _bounds;

        /// <summary>
        /// 是否为叶子节点
        /// </summary>
        public bool IsLeaf => _children == null;

        /// <summary>
        /// 节点深度
        /// </summary>
        public int Depth => _depth;

        public QuadTreeNode(BoundingBox bounds, int depth = 0)
        {
            _bounds = bounds;
            _depth = depth;
            _items = new List<QuadTreeItem<T>>();
        }

        /// <summary>
        /// 插入项目
        /// </summary>
        public bool Insert(T item, BoundingBox itemBounds)
        {
            if (!_bounds.Intersects(itemBounds))
                return false;

            if (IsLeaf)
            {
                _items.Add(new QuadTreeItem<T>(item, itemBounds));

                // 如果项目过多且未达到最大深度，则分裂
                if (_items.Count > MaxItemsPerNode && _depth < MaxDepth)
                {
                    Subdivide();
                }
                return true;
            }

            // 尝试插入到子节点
            bool inserted = false;
            foreach (var child in _children!)
            {
                if (child.Insert(item, itemBounds))
                    inserted = true;
            }

            return inserted;
        }

        /// <summary>
        /// 查询指定范围内的所有项目
        /// </summary>
        public List<T> Query(BoundingBox queryBounds)
        {
            var results = new List<T>();
            QueryInternal(queryBounds, results);
            return results;
        }

        private void QueryInternal(BoundingBox queryBounds, List<T> results)
        {
            if (!_bounds.Intersects(queryBounds))
                return;

            // 检查当前节点的项目
            foreach (var item in _items)
            {
                if (item.Bounds.Intersects(queryBounds) && !results.Contains(item.Data))
                {
                    results.Add(item.Data);
                }
            }

            // 递归检查子节点
            if (!IsLeaf)
            {
                foreach (var child in _children!)
                {
                    child.QueryInternal(queryBounds, results);
                }
            }
        }

        /// <summary>
        /// 查询包含指定点的所有项目
        /// </summary>
        public List<T> QueryPoint(double x, double y)
        {
            var results = new List<T>();
            QueryPointInternal(x, y, results);
            return results;
        }

        private void QueryPointInternal(double x, double y, List<T> results)
        {
            if (!_bounds.Contains(x, y))
                return;

            foreach (var item in _items)
            {
                if (item.Bounds.Contains(x, y) && !results.Contains(item.Data))
                {
                    results.Add(item.Data);
                }
            }

            if (!IsLeaf)
            {
                foreach (var child in _children!)
                {
                    child.QueryPointInternal(x, y, results);
                }
            }
        }

        /// <summary>
        /// 删除项目
        /// </summary>
        public bool Remove(T item)
        {
            // 检查当前节点
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_items[i].Data, item))
                {
                    _items.RemoveAt(i);
                    return true;
                }
            }

            // 递归检查子节点
            if (!IsLeaf)
            {
                foreach (var child in _children!)
                {
                    if (child.Remove(item))
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 清空所有项目
        /// </summary>
        public void Clear()
        {
            _items.Clear();
            _children = null;
        }

        /// <summary>
        /// 获取所有项目数量
        /// </summary>
        public int Count()
        {
            int count = _items.Count;
            if (!IsLeaf)
            {
                foreach (var child in _children!)
                {
                    count += child.Count();
                }
            }
            return count;
        }

        /// <summary>
        /// 分裂节点为四个子节点
        /// </summary>
        private void Subdivide()
        {
            double midX = _bounds.CenterX;
            double midY = _bounds.CenterY;

            _children = new QuadTreeNode<T>[4];

            // 西北
            _children[0] = new QuadTreeNode<T>(
                new BoundingBox(_bounds.MinX, midY, midX, _bounds.MaxY), _depth + 1);
            // 东北
            _children[1] = new QuadTreeNode<T>(
                new BoundingBox(midX, midY, _bounds.MaxX, _bounds.MaxY), _depth + 1);
            // 西南
            _children[2] = new QuadTreeNode<T>(
                new BoundingBox(_bounds.MinX, _bounds.MinY, midX, midY), _depth + 1);
            // 东南
            _children[3] = new QuadTreeNode<T>(
                new BoundingBox(midX, _bounds.MinY, _bounds.MaxX, midY), _depth + 1);

            // 将现有项目重新分配到子节点
            var itemsToRedistribute = new List<QuadTreeItem<T>>(_items);
            _items.Clear();

            foreach (var item in itemsToRedistribute)
            {
                bool insertedToChild = false;
                foreach (var child in _children)
                {
                    if (child._bounds.Contains(item.Bounds))
                    {
                        child._items.Add(item);
                        insertedToChild = true;
                        break;
                    }
                }

                // 如果项目跨越多个子节点，保留在当前节点
                if (!insertedToChild)
                {
                    _items.Add(item);
                }
            }
        }
    }

    /// <summary>
    /// 四叉树项目包装器
    /// </summary>
    internal struct QuadTreeItem<T>
    {
        public T Data { get; }
        public BoundingBox Bounds { get; }

        public QuadTreeItem(T data, BoundingBox bounds)
        {
            Data = data;
            Bounds = bounds;
        }
    }

    /// <summary>
    /// 四叉树 - 封装的空间索引结构
    /// </summary>
    /// <typeparam name="T">存储的数据类型</typeparam>
    public class QuadTree<T> where T : class
    {
        private readonly QuadTreeNode<T> _root;

        /// <summary>
        /// 根节点边界
        /// </summary>
        public BoundingBox Bounds => _root.Bounds;

        /// <summary>
        /// 项目总数
        /// </summary>
        public int Count => _root.Count();

        public QuadTree(BoundingBox bounds)
        {
            _root = new QuadTreeNode<T>(bounds);
        }

        public QuadTree(double minX, double minY, double maxX, double maxY)
            : this(new BoundingBox(minX, minY, maxX, maxY))
        {
        }

        /// <summary>
        /// 插入项目
        /// </summary>
        public bool Insert(T item, BoundingBox bounds)
        {
            return _root.Insert(item, bounds);
        }

        /// <summary>
        /// 查询范围内的项目
        /// </summary>
        public List<T> Query(BoundingBox bounds)
        {
            return _root.Query(bounds);
        }

        /// <summary>
        /// 查询包含点的项目
        /// </summary>
        public List<T> QueryPoint(double x, double y)
        {
            return _root.QueryPoint(x, y);
        }

        /// <summary>
        /// 删除项目
        /// </summary>
        public bool Remove(T item)
        {
            return _root.Remove(item);
        }

        /// <summary>
        /// 清空所有项目
        /// </summary>
        public void Clear()
        {
            _root.Clear();
        }
    }
}
