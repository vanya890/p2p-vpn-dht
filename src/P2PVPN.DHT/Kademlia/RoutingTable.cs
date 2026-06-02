using System;
using System.Collections.Generic;
using System.Linq;
using P2PVPN.Core.Models;
using P2PVPN.Core.Interfaces;

namespace P2PVPN.DHT.Kademlia
{
    /// <summary>
    /// Kademlia bucket for storing peer nodes
    /// K-bucket organizes nodes by distance, typically k=20
    /// </summary>
    internal class KBucket
    {
        private readonly int _k;
        private readonly ILogger _logger;
        private readonly List<PeerNode> _nodes;
        private DateTime _lastUpdated;

        public int Count => _nodes.Count;
        public IEnumerable<PeerNode> Nodes => _nodes.AsReadOnly();

        public KBucket(int k, ILogger logger)
        {
            _k = k;
            _logger = logger;
            _nodes = new List<PeerNode>();
            _lastUpdated = DateTime.UtcNow;
        }

        public bool TryAdd(PeerNode node)
        {
            if (_nodes.Any(n => n.NodeId.Equals(node.NodeId)))
            {
                // Move to end (most recently seen)
                _nodes.RemoveAll(n => n.NodeId.Equals(node.NodeId));
                _nodes.Add(node);
                return true;
            }

            if (_nodes.Count < _k)
            {
                _nodes.Add(node);
                _lastUpdated = DateTime.UtcNow;
                return true;
            }

            // Bucket is full
            return false;
        }

        public void Remove(PeerNode node)
        {
            _nodes.RemoveAll(n => n.NodeId.Equals(node.NodeId));
        }

        public bool Contains(PeerNode node)
        {
            return _nodes.Any(n => n.NodeId.Equals(node.NodeId));
        }

        public List<PeerNode> GetNearestNodes(int count)
        {
            return _nodes.OrderByDescending(n => n.LastSeen).Take(count).ToList();
        }

        public DateTime LastUpdated => _lastUpdated;

        public void UpdateLastActivity()
        {
            _lastUpdated = DateTime.UtcNow;
        }
    }

    /// <summary>
    /// Kademlia routing table for storing and retrieving peer nodes
    /// Uses 160 k-buckets (one for each bit position in the 160-bit node ID)
    /// </summary>
    internal class RoutingTable
    {
        private readonly NodeId _localNodeId;
        private readonly int _k;
        private readonly ILogger _logger;
        private readonly KBucket[] _buckets;

        public RoutingTable(NodeId localNodeId, int k, ILogger logger)
        {
            _localNodeId = localNodeId;
            _k = k;
            _logger = logger;
            _buckets = new KBucket[160];
            for (int i = 0; i < 160; i++)
            {
                _buckets[i] = new KBucket(k, logger);
            }
        }

        public void Add(PeerNode node)
        {
            if (node.NodeId.Equals(_localNodeId))
                return;

            int bucketIndex = GetBucketIndex(node.NodeId);
            if (!_buckets[bucketIndex].TryAdd(node))
            {
                _logger.Debug($"K-bucket {bucketIndex} is full, cannot add node {node}");
            }
        }

        public void Remove(PeerNode node)
        {
            int bucketIndex = GetBucketIndex(node.NodeId);
            _buckets[bucketIndex].Remove(node);
        }

        public List<PeerNode> FindNearest(NodeId targetId, int count)
        {
            var result = new List<PeerNode>();
            int bucketIndex = GetBucketIndex(targetId);

            // Start from the target bucket and expand outward
            result.AddRange(_buckets[bucketIndex].GetNearestNodes(count));

            if (result.Count < count)
            {
                for (int i = 1; result.Count < count && i <= bucketIndex; i++)
                {
                    if (bucketIndex - i >= 0)
                        result.AddRange(_buckets[bucketIndex - i].GetNearestNodes(count - result.Count));
                }

                for (int i = 1; result.Count < count && i < 160 - bucketIndex; i++)
                {
                    if (bucketIndex + i < 160)
                        result.AddRange(_buckets[bucketIndex + i].GetNearestNodes(count - result.Count));
                }
            }

            return result.OrderBy(n => n.NodeId.Distance(targetId)).Take(count).ToList();
        }

        public bool Contains(PeerNode node)
        {
            int bucketIndex = GetBucketIndex(node.NodeId);
            return _buckets[bucketIndex].Contains(node);
        }

        private int GetBucketIndex(NodeId nodeId)
        {
            int distance = _localNodeId.Distance(nodeId);
            return Math.Max(0, Math.Min(distance - 1, 159));
        }

        public int TotalNodes => _buckets.Sum(b => b.Count);

        public IEnumerable<PeerNode> GetAllNodes()
        {
            return _buckets.SelectMany(b => b.Nodes);
        }
    }
}
