using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Zxl.AssetAnalyzer
{
    // This window only needs the static guide. It never holds the analyzer, index or a project asset.
    internal sealed class GuideWindow : EditorWindow
    {
        const string SearchControl="AssetAnalyzerGuideSearch";
        const float ToolbarHeight=38, FooterHeight=42, TitleHeight=44, Gap=10;
        static string PrefKey=>"Zxl.AssetAnalyzer.Guide.1."+Application.dataPath;
        static GuideBook.Chapter[] Chapters=>GuideBook.Chapters;

        [Serializable]
        sealed class Bookmark
        {
            public int sourceChapter,sourceSection,chapter,section;
            public float reading;
            public bool english;
            public GuidePoint Source=>new GuidePoint(sourceChapter,sourceSection);
            public GuidePoint Focus=>new GuidePoint(chapter,section);
        }

        sealed class Card
        {
            internal GuideBook.Entry entry;
            internal GUIContent title,body,query;
            internal Rect box,heading,paragraph,example,copy;
        }

        readonly List<GuidePoint> hits=new List<GuidePoint>();
        readonly List<GUIContent> labels=new List<GUIContent>();
        readonly List<Card> cards=new List<Card>();
        Bookmark previous;
        GuidePoint origin,focus;
        bool english,revealRow,find,opened;
        string term="",listTitle,positionText;
        GUIContent pageTitle;
        int hit=-1,measuredChapter=-1;
        float measuredWidth,contentHeight,pendingReading=-1;
        Vector2 navScroll,scroll;
        GUIStyle headline,heading,body,example,row,match,small;
        bool dark;
        string T(string cn,string en)=>english?en:cn;
        bool Searching=>!string.IsNullOrWhiteSpace(term);
        int Selected=>Searching?hit:focus.chapter;
        int Count=>Searching?hits.Count:Chapters.Length;

        internal static void Open(GuidePoint context,bool english)
        {
            var w=GetWindow<GuideWindow>();
            // A new context goes straight to its instructions. A repeat visit resumes reading.
            bool resume=!w.opened && w.previous!=null && w.previous.Source.Same(context);
            if(w.opened) w.previous=w.Capture();
            w.opened=true;
            w.origin=context;
            w.english=english;
            w.term="";
            w.RebuildNavigation();
            if(resume) w.RestorePrevious();
            else w.Jump(context);
            w.Show();
            w.Focus();
        }

        static bool Valid(GuidePoint at)=>at.chapter>=0 && at.chapter<Chapters.Length &&
            at.section>=0 && at.section<Chapters[at.chapter].entries.Count;

        void OnEnable()
        {
            minSize=new Vector2(660,380);
            opened=false;
            previous=null;
            if(EditorPrefs.HasKey(PrefKey))
            {
                try { previous=JsonUtility.FromJson<Bookmark>(EditorPrefs.GetString(PrefKey)); }
                catch(ArgumentException) { previous=null; }
                if(previous!=null && (!Valid(previous.Focus) || !Valid(previous.Source) ||
                    !(previous.reading>=0 && previous.reading<Chapters[previous.chapter].entries.Count))) previous=null;
            }
            origin=previous?.Source??default;
            english=previous?.english??false;
            term="";
            RebuildNavigation();
            if(previous==null) Jump(origin);
            else RestorePrevious();
        }

        void OnDisable()
        {
            EditorPrefs.SetString(PrefKey,JsonUtility.ToJson(Capture()));
        }

        // Store the first visible section and fraction within it, independent of font and width.
        float Reading()
        {
            if(pendingReading>=0) return pendingReading;
            for(int i=cards.Count-1;i>=0;i--)
            {
                Rect box=cards[i].box;
                if(scroll.y>=box.y)
                    return i+Mathf.Min(.999f,(scroll.y-box.y)/(box.height+Gap));
            }
            return 0;
        }
        Bookmark Capture()=>new Bookmark{
            sourceChapter=origin.chapter,sourceSection=origin.section,chapter=focus.chapter,
            section=focus.section,reading=Reading(),english=english
        };
        void RestorePrevious()=>Jump(previous.Focus,previous.reading);

        void RebuildNavigation()
        {
            titleContent=new GUIContent(T("资源分析 · 使用说明","Asset Analyzer · Help"));
            measuredChapter=-1;
            Search(term,false);
        }
        void Search(string text,bool selectFirst)
        {
            term=text;
            hit=-1;
            navScroll=Vector2.zero;
            GuideBook.Search(term,hits);
            labels.Clear();
            if(Searching)
            {
                listTitle=T("搜索结果","Matches")+"  ·  "+hits.Count;
                for(int i=0;i<hits.Count;i++)
                {
                    GuidePoint at=hits[i];
                    var chapter=Chapters[at.chapter];
                    string name=chapter.entries[at.section].Title(english);
                    labels.Add(new GUIContent(name,chapter.Title(english)+" / "+name));
                    if(at.Same(focus)) hit=i;
                }
                if(selectFirst && hits.Count>0) { hit=0; Jump(hits[0]); }
            }
            else
            {
                listTitle=T("使用说明目录","Contents");
                for(int i=0;i<Chapters.Length;i++)
                {
                    string name=Chapters[i].Title(english);
                    labels.Add(new GUIContent(name,name));
                }
            }
            UpdatePageLabels();
        }
        void UpdatePageLabels()
        {
            pageTitle=new GUIContent(Chapters[focus.chapter].Title(english));
            positionText=(Selected+1)+"  /  "+Count;
            revealRow=true;
        }
        void Jump(GuidePoint point,float reading=-1)
        {
            focus=point;
            pendingReading=reading<0?point.section:reading;
            UpdatePageLabels();
            Repaint();
        }
        void SelectRow(int index)
        {
            if(index<0 || index>=Count) return;
            if(Searching) { hit=index; Jump(hits[hit]); }
            else Jump(new GuidePoint(index));
        }
        void ClearSearch()
        {
            find=false;
            GUI.FocusControl(null);
            Search("",false);
            Repaint();
        }

        void Styles()
        {
            if(body!=null && dark==EditorGUIUtility.isProSkin) return;
            dark=EditorGUIUtility.isProSkin;
            measuredChapter=-1;
            headline=new GUIStyle(EditorStyles.boldLabel){fontSize=17,clipping=TextClipping.Clip};
            heading=new GUIStyle(EditorStyles.boldLabel){fontSize=14,wordWrap=true,fixedHeight=0};
            body=new GUIStyle(EditorStyles.label){fontSize=13,wordWrap=true,fixedHeight=0,alignment=TextAnchor.UpperLeft};
            example=new GUIStyle(body){fontSize=12,alignment=TextAnchor.MiddleLeft};
            row=new GUIStyle(EditorStyles.label){fontSize=12,wordWrap=true,fixedHeight=0,clipping=TextClipping.Clip,alignment=TextAnchor.MiddleLeft};
            match=new GUIStyle(row){wordWrap=true,alignment=TextAnchor.UpperLeft};
            small=new GUIStyle(EditorStyles.miniLabel){clipping=TextClipping.Clip,alignment=TextAnchor.MiddleLeft};
        }
        static void Fill(Rect area,Color color)
        {
            if(Event.current.type==EventType.Repaint) EditorGUI.DrawRect(area,color);
        }
        Color Accent=>dark?new Color(.25f,.76f,.70f):new Color(.02f,.45f,.42f);
        Color Shade=>new Color(0,0,0,dark ? .15f : .055f);

        void OnGUI()
        {
            Styles();
            float width=position.width,height=position.height;
            if(width<450 || height<190)
            {
                EditorGUI.HelpBox(new Rect(8,8,Mathf.Max(10,width-16),52),
                    T("请拉宽或拉高窗口以阅读说明。","Make this pane larger to read the guide."),MessageType.Info);
                return;
            }
            Toolbar(width);
            float left=Mathf.Clamp(width*.29f,190,286);
            Navigation(new Rect(0,ToolbarHeight,left,height-ToolbarHeight));
            var page=new Rect(left,ToolbarHeight,width-left,height-ToolbarHeight-FooterHeight);
            if(Searching && hits.Count==0)
            {
                EditorGUI.HelpBox(new Rect(page.x+12,page.y+16,page.width-24,66),
                    T("找不到相关说明。请缩短关键词，或点「清空」返回目录。","No results. Try a shorter term or click Clear to return to the contents."),MessageType.Info);
                return;
            }
            GUI.Label(new Rect(page.x+16,page.y+4,page.width-24,TitleHeight-8),pageTitle,headline);
            Document(new Rect(page.x,page.y+TitleHeight,page.width,page.height-TitleHeight));
            Footer(new Rect(left,height-FooterHeight,page.width,FooterHeight));
        }

        void Toolbar(float width)
        {
            var ev=Event.current;
            if(ev.type==EventType.KeyDown)
            {
                if((ev.control || ev.command) && ev.keyCode==KeyCode.F)
                {
                    find=true;
                    ev.Use();
                    Repaint();
                }
                else if(ev.keyCode==KeyCode.Escape && (find || Searching || GUI.GetNameOfFocusedControl()==SearchControl))
                { ClearSearch(); ev.Use(); }
            }
            Fill(new Rect(0,0,width,ToolbarHeight),Shade);
            float end=width-292;
            GUI.SetNextControlName(SearchControl);
            string next=EditorGUI.TextField(new Rect(10,10,end-16,19),term,EditorStyles.toolbarSearchField);
            // The consumed shortcut event cannot resolve the named text field.
            // Try on the next layout, with one repaint fallback if focus was not assigned.
            if(find && (ev.type==EventType.Layout || ev.type==EventType.Repaint))
            {
                EditorGUI.FocusTextInControl(SearchControl);
                find=ev.type==EventType.Layout && GUI.GetNameOfFocusedControl()!=SearchControl;
            }
            if(next!=term) Search(next,true);
            if(term.Length==0 && GUI.GetNameOfFocusedControl()!=SearchControl)
                GUI.Label(new Rect(30,9,end-46,19),T("搜索说明  Ctrl / ⌘ F","Search guide  Ctrl / ⌘ F"),small);
            using(new EditorGUI.DisabledScope(term.Length==0))
                if(GUI.Button(new Rect(end,8,52,22),T("清空","Clear"))) ClearSearch();
            if(GUI.Button(new Rect(end+60,8,80,22),T("当前页面","Context")))
            { ClearSearch(); Jump(origin); }
            using(new EditorGUI.DisabledScope(previous==null))
                if(GUI.Button(new Rect(end+144,8,80,22),T("继续阅读","Resume")))
                { ClearSearch(); RestorePrevious(); }
            if(GUI.Button(new Rect(end+232,8,50,22),T("EN","中文")))
            {
                pendingReading=Reading();
                english=!english;
                RebuildNavigation();
                Repaint();
            }
        }

        void Navigation(Rect area)
        {
            Fill(area,Shade);
            GUI.Label(new Rect(area.x+12,area.y+2,area.width-20,32),listTitle,EditorStyles.boldLabel);
            area.yMin+=36;
            float stride=Searching?(english?78:62):(english?40:32);
            float width=area.width-19;
            int current=Selected;
            if(revealRow && current>=0)
            {
                float top=current*stride;
                navScroll.y=Mathf.Clamp(navScroll.y,top+stride-area.height,top);
                revealRow=false;
            }
            float height=labels.Count*stride;
            navScroll.y=Mathf.Clamp(navScroll.y,0,Mathf.Max(0,height-area.height));
            navScroll=GUI.BeginScrollView(area,navScroll,new Rect(0,0,width,height),false,true);
            var visible=new Slice(labels.Count,navScroll.y,area.height,stride,1);
            for(int i=visible.first;i<visible.end;i++)
            {
                float y=i*stride;
                Rect rect=new Rect(0,y,width,stride);
                if(i==current)
                {
                    var tint=Accent;
                    tint.a=.16f;
                    Fill(rect,tint);
                    Fill(new Rect(0,y,3,stride),Accent);
                }
                if(Searching)
                {
                    GUI.Label(new Rect(12,y+3,width-18,18),Chapters[hits[i].chapter].Title(english),small);
                    GUI.Label(new Rect(12,y+21,width-18,stride-23),labels[i],match);
                }
                else
                    GUI.Label(new Rect(12,y,width-18,stride),labels[i],row);
                if(GUI.Button(rect,GUIContent.none,GUIStyle.none))
                {
                    GUI.FocusControl(null);
                    SelectRow(i);
                }
            }
            GUI.EndScrollView();
        }

        void Measure(float width)
        {
            if(measuredChapter==focus.chapter && measuredWidth==width) return;
            if(pendingReading<0) pendingReading=Reading();
            cards.Clear();
            float w=Mathf.Min(900,width-28);
            float x=Mathf.Floor((width-w)*.5f),y=0;
            float inner=w-28;
            foreach(var entry in Chapters[focus.chapter].entries)
            {
                string prefix=entry.kind==GuideKind.Risk?T("注意  ·  ","Caution  ·  "):
                    entry.kind==GuideKind.Tip?T("提示  ·  ","Tip  ·  "):"";
                var card=new Card{
                    entry=entry,
                    title=new GUIContent(prefix+entry.Title(english)),
                    body=new GUIContent(entry.Body(english))
                };
                float start=y;
                y+=11;
                card.heading=new Rect(x+14,y,inner,Mathf.Ceil(heading.CalcHeight(card.title,inner))+2);
                y=card.heading.yMax+5;
                card.paragraph=new Rect(x+14,y,inner,Mathf.Ceil(body.CalcHeight(card.body,inner))+2);
                y=card.paragraph.yMax;
                if(entry.query!=null)
                {
                    card.query=new GUIContent(entry.query);
                    float queryWidth=inner-82;
                    float h=Mathf.Max(32,Mathf.Ceil(example.CalcHeight(card.query,queryWidth))+10);
                    card.example=new Rect(x+22,y+9,queryWidth,h);
                    card.copy=new Rect(x+w-76,y+9+(h-22)*.5f,56,22);
                    y=card.example.yMax;
                }
                y+=12;
                card.box=new Rect(x,start,w,y-start);
                cards.Add(card);
                y+=Gap;
            }
            contentHeight=y;
            measuredWidth=width;
            measuredChapter=focus.chapter;
        }

        void Document(Rect area)
        {
            float width=area.width-19;
            Measure(width);
            if(pendingReading>=0)
            {
                int index=Mathf.Clamp((int)pendingReading,0,cards.Count-1);
                Rect box=cards[index].box;
                scroll.y=box.y+(pendingReading-index)*(box.height+Gap);
                pendingReading=-1;
            }
            scroll.y=Mathf.Clamp(scroll.y,0,Mathf.Max(0,contentHeight-area.height));
            scroll=GUI.BeginScrollView(area,scroll,new Rect(0,0,width,contentHeight),false,true);
            for(int i=0;i<cards.Count;i++)
            {
                var card=cards[i];
                if(card.box.yMax<scroll.y) continue;
                if(card.box.y>scroll.y+area.height) break;
                DrawCard(card,i==focus.section);
            }
            GUI.EndScrollView();
        }
        void DrawCard(Card card,bool active)
        {
            Rect box=card.box;
            var kind=card.entry.kind;
            bool risk=kind==GuideKind.Risk;
            Color line=risk?new Color(.96f,.45f,.26f):Accent;
            Color tint=line;
            tint.a=risk ? .12f : .075f;
            Fill(box,kind==GuideKind.Text?Shade:tint);
            if(active || kind!=GuideKind.Text)
                Fill(new Rect(box.x,box.y,active?4:2,box.height),line);
            if(active && Searching)
            {
                Fill(new Rect(box.x,box.y,box.width,1),line);
                Fill(new Rect(box.x,box.yMax-1,box.width,1),line);
                Fill(new Rect(box.xMax-1,box.y,1,box.height),line);
            }
            GUI.Label(card.heading,card.title,heading);
            GUI.Label(card.paragraph,card.body,body);
            if(card.query==null) return;
            Fill(new Rect(box.x+14,card.example.y,box.width-28,card.example.height),Shade);
            GUI.Label(card.example,card.query,example);
            if(GUI.Button(card.copy,T("复制","Copy")))
            {
                EditorGUIUtility.systemCopyBuffer=card.entry.query;
                ShowNotification(new GUIContent(T("已复制查询条件","Query copied")));
            }
        }
        void Footer(Rect area)
        {
            Fill(area,Shade);
            float center=area.center.x;
            GUI.Label(new Rect(center-40,area.y+10,80,22),positionText,EditorStyles.centeredGreyMiniLabel);
            int current=Selected;
            using(new EditorGUI.DisabledScope(current<=0))
                if(GUI.Button(new Rect(center-128,area.y+9,88,24),Searching?T("上一条","Prev hit"):T("上一页","Previous")))
                    SelectRow(current-1);
            using(new EditorGUI.DisabledScope(current>=Count-1))
                if(GUI.Button(new Rect(center+40,area.y+9,88,24),Searching?T("下一条","Next hit"):T("下一页","Next")))
                    SelectRow(current+1);
        }
    }
}
