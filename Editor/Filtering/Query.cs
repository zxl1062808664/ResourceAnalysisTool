using System;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Zxl.AssetAnalyzer
{
    internal sealed class Query
    {
        readonly List<string> tokens=new List<string>();
        int pos;
        internal int top;
        internal List<Sort> order=new List<Sort>();
        internal Func<Row,bool> match;
        static readonly Regex Lexer=new Regex(@"(?:[^\s()""']+|""[^""]*""|'[^']*')+|[()]");
        static readonly Regex Compare=new Regex(@"^(?<key>\w+)(?::(?<op>>=|<=|!=|>|<|=|~)?|(?<op>>=|<=|!=|>|<|=|~))(?<val>.*)$");
        static bool Is(string a,string b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
        internal Query(string input)
        {
            var parts=Lexer.Matches(input??"").Cast<Match>().Select(m=>m.Value).ToList();
            for(int i=0;i<parts.Count;i++)
            {
                var t=parts[i];
                if(t.StartsWith("sort:",StringComparison.OrdinalIgnoreCase))
                {
                    foreach(var s in t.Substring(5).Split(','))
                    {
                        string k=s.TrimStart('-','+');
                        if(!Columns.By.ContainsKey(k)) throw new FormatException("Sort? "+k);
                        bool desc=s.StartsWith("-");
                        if(i+1<parts.Count && (Is(parts[i+1],"asc") || Is(parts[i+1],"desc"))) desc=Is(parts[++i],"desc");
                        order.Add(new Sort(k,desc));
                    }
                }
                else if(t.StartsWith("top:",StringComparison.OrdinalIgnoreCase)) top=int.Parse(t.Substring(4));
                else tokens.Add(t);
            }
            match=tokens.Count==0?(Func<Row,bool>)(_=>true):Or();
            if(pos!=tokens.Count) throw new FormatException("Unexpected · "+tokens[pos]);
        }
        bool Take(string token)
        {
            if(pos>=tokens.Count || !Is(tokens[pos],token)) return false;
            pos++; return true;
        }
        Func<Row,bool> Or()
        {
            var a=And();
            while(Take("OR") || Take("||")) { var left=a; var right=And(); a=r=>left(r)||right(r); }
            return a;
        }
        Func<Row,bool> And()
        {
            var a=Unary();
            while(pos<tokens.Count && tokens[pos]!=")" && !Is(tokens[pos],"OR") && tokens[pos]!="||")
            {
                if(!Take("AND")) Take("&&");
                var left=a; var right=Unary(); a=r=>left(r)&&right(r);
            }
            return a;
        }
        Func<Row,bool> Unary()
        {
            if(Take("NOT") || Take("!")) { var p=Unary();return r=>!p(r); }
            if(Take("(")) { var p=Or(); if(!Take(")")) throw new FormatException("Missing )"); return p; }
            if(pos>=tokens.Count || tokens[pos]==")") throw new FormatException("Missing expression / 条件不完整");
            var t=tokens[pos++];
            if(t.StartsWith("-")) { var p=Term(t.Substring(1)); return r=>!p(r); }
            return Term(t);
        }
        static bool Contains(string s,string v)=>(s??"").IndexOf(v,StringComparison.OrdinalIgnoreCase)>=0;
        static double Number(string value,string unit)
        {
            if(Is(value,"true")) return 1;
            if(Is(value,"false")) return 0;
            if(unit=="date") return DateTime.Parse(value,CultureInfo.InvariantCulture,DateTimeStyles.AssumeLocal).ToUniversalTime().Ticks;
            var m=Regex.Match(value,@"^(\d+(?:\.\d+)?)(%|[kmgt]?i?b?)$",RegexOptions.IgnoreCase);
            if(!m.Success) throw new FormatException("Number? "+value);
            string suffix=m.Groups[2].Value.ToLowerInvariant();
            double factor=suffix=="%"?.01:suffix.Length==0?1:Math.Pow(1024,"kmgt".IndexOf(suffix[0])+1);
            return double.Parse(m.Groups[1].Value,CultureInfo.InvariantCulture)*factor;
        }
        static Func<Row,bool> Term(string term)
        {
            var m=Compare.Match(term);
            if(!m.Success)
            {
                var v=term.Trim('"','\'');
                return r=>Contains(r.Path,v)||Contains(r.f.id,v)||Contains(r.address,v)||Contains(r.mark?.note,v);
            }
            var key=m.Groups["key"].Value;
            var op=m.Groups["op"].Value;
            var value=m.Groups["val"].Value.Trim('"','\'');
            if(Is(key,"regex")) { key="path";op="~"; }
            if(!Columns.By.TryGetValue(key,out var c)) throw new FormatException("Field? "+key);
            if(value=="?") return r=>c.numeric?c.number(r)<0:string.IsNullOrEmpty(c.value(r));
            if(c.numeric && c.key!="status" && op!="~")
            {
                double n=Number(value,c.unit);
                return r=>{
                    var a=c.number(r);
                    if(a<0) return false;
                    switch(op){case ">":return a>n;case ">=":return a>=n;case "<":return a<n;
                        case "<=":return a<=n;case "!=":return a!=n;default:return a==n;}
                };
            }
            Regex re=op=="~"?new Regex(value,RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(50)):null;
            return r=>{
                string s=c.Show(r);
                if(re!=null) return re.IsMatch(s);
                var raw=c.key=="status"?r.state.ToString():c.key=="category"?r.category:s;
                if(op=="=" || op=="!=") return (Is(s,value)||Is(raw,value)) != (op=="!=");
                return Contains(s,value)||Contains(raw,value);
            };
        }
    }
}
