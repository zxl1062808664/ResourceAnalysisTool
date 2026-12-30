using System;
using System.Collections.Generic;
using System.Linq;

namespace Zxl.AssetAnalyzer
{
    internal static class Graph
    {
        internal static HashSet<Row> Walk(IEnumerable<Row> roots,bool reverse=false,Func<Row,bool> accept=null)
        {
            var seen=new HashSet<Row>(roots);
            var q=new Queue<Row>(seen);
            while(q.Count>0)
            {
                var node=q.Dequeue();
                foreach(var n in reverse?node.prev:node.next)
                    if((accept==null || accept(n)) && seen.Add(n)) q.Enqueue(n);
            }
            return seen;
        }

        static void Propagate(Index x)
        {
            var q=new Queue<Row>();
            foreach(var row in x.rows)
            {
                row.referenceFacts|=ReferenceClasses.Signal(row.state);
                if(row.incomplete || (x.limited && (int)row.state<(int)Usage.Possible)) row.Hint(Usage.Unknown,"Coverage / 覆盖不完整");
                if(row.state!=Usage.Candidate) { row.depth=0; q.Enqueue(row); }
            }
            while(q.Count>0)
            {
                var r=q.Dequeue();
                var tag=(int)r.state>=(int)Usage.Dynamic && r.state!=Usage.Protected?Usage.Indirect:r.state;
                if(tag==Usage.Protected) tag=Usage.Possible;
                foreach(var n in r.next)
                {
                    bool push=false;
                    // A guessed path in a reachable config is still a guess.
                    if(r.possibleLinks==null || !r.possibleLinks.Contains(n.Path))
                    {
                        var facts=n.referenceFacts | r.referenceFacts;
                        if(n.referenceFacts!=facts) { n.referenceFacts=facts; push=true; }
                    }
                    if((int)n.state<(int)tag || (n.state==tag && n.depth>r.depth+1))
                    {
                        n.state=tag; n.depth=r.depth+1; n.parent=r.Path; push=true;
                    }
                    foreach(var s in r.scopes) if(!n.scopes.Contains(s)) { n.scopes.Add(s); push=true; }
                    if(push) q.Enqueue(n);
                }
            }
        }

        // Iterative Kosaraju prevents stack overflow in deep dependency chains.
        static void Cycles(List<Row> rows)
        {
            var seen=new HashSet<Row>(); var order=new Stack<Row>();
            var stack=new Stack<(Row node,bool done)>();
            foreach(var r in rows)
            {
                stack.Push((r,false));
                while(stack.Count>0)
                {
                    var frame=stack.Pop();
                    if(frame.done) { order.Push(frame.node); continue; }
                    if(!seen.Add(frame.node)) continue;
                    stack.Push((frame.node,true));
                    foreach(var n in frame.node.next) if(!seen.Contains(n)) stack.Push((n,false));
                }
            }
            seen.Clear();
            while(order.Count>0)
            {
                var n=order.Pop(); if(!seen.Add(n)) continue;
                var group=new List<Row>{n};
                for(int i=0;i<group.Count;i++) foreach(var src in group[i].prev) if(seen.Add(src)) group.Add(src);
                if(group.Count>1) foreach(var r in group) {r.cycle=true; r.Warn("Cycle / 循环依赖");}
            }
        }
        static void Islands(List<Row> rows)
        {
            int group=0;
            foreach(var root in rows.Where(r=>r.Candidate && r.island==0))
            {
                var q=new Queue<Row>(); root.island=++group; q.Enqueue(root);
                while(q.Count>0)
                {
                    var row=q.Dequeue();
                    foreach(var other in row.next.Concat(row.prev))
                        if(other.Candidate && other.island==0) { other.island=group; q.Enqueue(other); }
                }
            }
        }

        internal static bool Similar(Row a,Row b)
        {
            if(a==b || a.f.hash!=null && a.f.hash==b.f.hash) return false;
            if(a.f.signature!=null && a.f.signature==b.f.signature) return true;
            if(string.IsNullOrEmpty(a.f.textureHash) || string.IsNullOrEmpty(b.f.textureHash)) return false;
            ulong d=Convert.ToUInt64(a.f.textureHash,16)^Convert.ToUInt64(b.f.textureHash,16);
            for(int i=0;i<5 && d>0;i++) d&=d-1;
            return d==0;
        }
        static IEnumerable<int> Buckets(string h)
        {
            ulong bits=Convert.ToUInt64(h,16);
            for(int i=0;i<6;i++) yield return (i<<12)|(int)((bits>>(11*i))&2047);
        }
        internal static IEnumerable<float> Analyze(Index x,Options options)
        {
            Propagate(x); Cycles(x.rows); Islands(x.rows);
            foreach(var group in x.rows.Where(r=>!string.IsNullOrEmpty(r.f.hash)).GroupBy(r=>r.f.hash))
                foreach(var row in group) row.copies=group.Count();
            var shapes=x.rows.Where(r=>!string.IsNullOrEmpty(r.f.signature)).ToLookup(r=>r.f.signature);
            var buckets=new Dictionary<int,List<Row>>();
            foreach(var r in x.rows.Where(r=>!string.IsNullOrEmpty(r.f.textureHash)))
                foreach(int b in Buckets(r.f.textureHash))
                {
                    if(!buckets.TryGetValue(b,out var set)) buckets.Add(b,set=new List<Row>());
                    set.Add(r);
                }
            for(int i=0;i<x.rows.Count;i++)
            {
                Row r=x.rows[i];
                if(options.similarity)
                {
                    if(!string.IsNullOrEmpty(r.f.signature)) r.similar=shapes[r.f.signature].Count(v=>Similar(r,v));
                    if(!string.IsNullOrEmpty(r.f.textureHash)) r.similar=Buckets(r.f.textureHash).SelectMany(b=>buckets[b]).Distinct().Count(v=>Similar(r,v));
                }
                var all=Walk(new[]{r});
                r.depSize=all.Sum(a=>a.f.size); r.depMemory=Sum(all,a=>a.f.memory);
                r.partial=all.Any(a=>a.f.memory<0);
                var above=Walk(new[]{r},true); above.Remove(r); above.ExceptWith(r.prev); r.indirect=above.Count;
                if(r.f.type=="Texture2D" && r.f.pixels>0 && !r.prev.Any(a=>a.f.Ext.StartsWith("spriteatlas")) && r.f.path.Contains("/Sprites/"))
                    r.Warn("Review atlas / 检查图集归属");
                if(r.bundles.Count>1) r.Warn("Multiple bundles / 多包收录");
                if((r.f.Ext=="shader" || r.f.Ext=="shadergraph") && r.prev.Count==0) r.Warn("Shader has no incoming references / 着色器未发现引用");
                if(r.Candidate && (r.f.Ext=="mat" || r.f.Ext=="fbx")) r.Warn("Check material / mesh / 核对材质或网格");
                if(r.f.Ext=="prefab" && r.depSize>100L*1024*1024) r.Warn("Heavy prefab / 依赖过大");
                yield return (float)(i+1)/x.rows.Count;
            }
            ReferenceClasses.Classify(x);
        }

        internal static long Sum(IEnumerable<Row> rows,Func<Row,long> value)
        {
            long total=0; bool known=false;
            foreach(var r in rows) { long n=value(r); if(n>=0) {known=true;total+=n;} }
            return known?total:-1;
        }
        internal static void Compare(Index x,Index previous)
        {
            x.removed=previous.rows.Where(r=>!x.ids.ContainsKey(r.f.id)).Select(r=>r.Path).ToList();
            foreach(var r in x.rows)
            {
                if(!previous.ids.TryGetValue(r.f.id,out var old)) r.change="Added";
                else if(r.Path!=old.Path) r.change="Moved";
                else if(r.state!=old.state || r.f.artifactKey!=old.f.artifactKey || r.f.hash!=old.f.hash || r.packed!=old.packed || r.f.modified!=old.f.modified) r.change="Changed";
                else r.change="Same";
            }
        }
    }
}
