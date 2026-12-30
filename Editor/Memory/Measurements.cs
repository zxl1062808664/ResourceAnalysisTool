using System;
using System.IO;
using System.Linq;

using System.Reflection;
using UnityEngine;
using UnityEditor;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Profiling;
using Object = UnityEngine.Object;

namespace Zxl.AssetAnalyzer
{
    internal static class Measurements
    {
        internal static long TextureBytes(int w,int h,int bw,int bh,int bytes,bool mip)
        {
            if (Math.Min(Math.Min(w,h),Math.Min(bw,bh))<1 || bytes<1) return -1;
            long sum=0;
            while(true)
            {
                sum+=((long)w+bw-1)/bw*((h+bh-1)/bh)*bytes;
                if(!mip || (w==1 && h==1)) return sum;
                w=Math.Max(1,w/2); h=Math.Max(1,h/2);
            }
        }

        // Cross-target estimates only use formats whose storage layout is known.
        static long OverrideSize(int w,int h,string format,bool mip)
        {
            var astc=System.Text.RegularExpressions.Regex.Match(format,@"ASTC.*?(\d+)x(\d+)");
            if(astc.Success) return TextureBytes(w,h,int.Parse(astc.Groups[1].Value),int.Parse(astc.Groups[2].Value),16,mip);
            switch(format.Replace("Crunched",""))
            {
                case "DXT1": case "ETC_RGB4": case "ETC2_RGB4": case "ETC2_RGBA1": case "BC4": case "EAC_R":
                    return TextureBytes(w,h,4,4,8,mip);
                case "BC5": case "BC6H": case "BC7": case "DXT5": case "ETC2_RGBA8": case "EAC_RG":
                    return TextureBytes(w,h,4,4,16,mip);
                case "ARGB32": case "RGBA32": case "BGRA32": case "RFloat": return TextureBytes(w,h,1,1,4,mip);
                case "RGB24": return TextureBytes(w,h,1,1,3,mip);
                case "RGB16": case "ARGB16": case "RGBA16": case "R16": case "RHalf": return TextureBytes(w,h,1,1,2,mip);
                case "Alpha8": case "R8": return TextureBytes(w,h,1,1,1,mip);
                case "RGBAHalf": return TextureBytes(w,h,1,1,8,mip);
                case "RGBAFloat": return TextureBytes(w,h,1,1,16,mip);
                default: return -1;
            }
        }

        static void TextureData(FileInfoRow f,Texture2D t,TextureImporter ti,Options opt)
        {
            f.width=t.width; f.height=t.height; f.readable=t.isReadable; f.mip=t.mipmapCount>1;
            f.format=t.format.ToString();
            if (ti)
            {
                ti.GetSourceTextureWidthAndHeight(out f.sourceW,out f.sourceH);
                f.alpha=ti.DoesSourceTextureHaveAlpha();
            }
            if(opt.platform=="Active" || !ti)
            {
                var g=t.graphicsFormat;
                f.gpu=TextureBytes(f.width,f.height,(int)GraphicsFormatUtility.GetBlockWidth(g),
                    (int)GraphicsFormatUtility.GetBlockHeight(g),(int)GraphicsFormatUtility.GetBlockSize(g),f.mip);
            }
            else
            {
                var settings=ti.GetPlatformTextureSettings(opt.platform);
                if(!settings.overridden) settings=ti.GetDefaultPlatformTextureSettings();
                float scale=Math.Min(1f,(float)settings.maxTextureSize/Math.Max(1,Math.Max(f.sourceW,f.sourceH)));
                f.width=Math.Max(1,Mathf.RoundToInt(f.sourceW*scale)); f.height=Math.Max(1,Mathf.RoundToInt(f.sourceH*scale));
                f.format=(settings.format==TextureImporterFormat.Automatic ? ti.GetAutomaticFormat(opt.platform) : settings.format).ToString();
                f.gpu=OverrideSize(f.width,f.height,f.format,f.mip);
            }
            f.pixels=(long)f.width*f.height;
            if(f.gpu>=0) { f.memory=f.gpu*(f.readable?2:1); f.saving=f.readable?f.gpu:0; }
            if(f.sourceW>0 && (f.sourceW!=f.width || f.sourceH!=f.height)) f.warnings.Add("Scaled import / 导入时缩放");
            if(Math.Max(f.width,f.height)>=opt.largeTexture) f.warnings.Add("Large texture / 大纹理");
            if(f.readable) f.warnings.Add("Read/Write · CPU copy / 检查可读副本");
            if(f.mip && ti && ti.textureType==TextureImporterType.Sprite) f.warnings.Add("Sprite mipmaps / 检查多级纹理");
            if(f.gpu>=f.pixels*3) f.warnings.Add("Uncompressed / 检查压缩格式");
            if(opt.similarity && !Application.isBatchMode && SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.Null)
                Fingerprint(f,t);
        }

        static void Fingerprint(FileInfoRow f, Texture t)
        {
            var prev=RenderTexture.active;
            var rt=RenderTexture.GetTemporary(9,8,0,RenderTextureFormat.ARGB32);
            Texture2D small=null;
            try
            {
                Graphics.Blit(t,rt); RenderTexture.active=rt;
                small=new Texture2D(9,8,TextureFormat.RGBA32,false);
                small.ReadPixels(new Rect(0,0,9,8),0,0,false);
                Color[] c=small.GetPixels();
                ulong hash=0;
                for(int y=0;y<8;y++) for(int x=0;x<8;x++)
                {
                    int i=y*9+x;
                    hash=(hash<<1)|(c[i].grayscale*c[i].a>c[i+1].grayscale*c[i+1].a?1UL:0UL);
                }
                f.textureHash=hash.ToString("x16");
                f.transparent=(double)c.Count(p=>p.a<0.03f)/c.Length;
                if(f.transparent>0.6) f.warnings.Add("High transparent area (sample) / 透明区域较多");
            }
            finally { RenderTexture.active=prev; RenderTexture.ReleaseTemporary(rt); if(small) Object.DestroyImmediate(small); }
        }

        static void Hierarchy(FileInfoRow f,GameObject go,Options opt)
        {
            var nodes=go.GetComponentsInChildren<Transform>(true);
            f.nodes=nodes.Length; f.components=0; f.levels=0;
            foreach(var tr in nodes)
            {
                int level=0;
                for(var p=tr;p!=null;p=p.parent) level++;
                f.levels=Math.Max(level,f.levels);
                var c=tr.GetComponents<Component>(); f.components+=c.Length;
                if(c.Any(x=>x==null)) f.warnings.Add("Missing Script · "+tr.name);
            }
            var skinned=go.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            f.bones=skinned.SelectMany(s=>s.bones).Distinct().Count();
            var mats=go.GetComponentsInChildren<Renderer>(true).SelectMany(r=>r.sharedMaterials).ToArray();
            f.materials=mats.Where(m=>m).Distinct().Count();
            if(mats.Any(m=>!m)) f.warnings.Add("Empty material slot / 空材质槽");
            var meshes=go.GetComponentsInChildren<MeshFilter>(true).Select(m=>m.sharedMesh)
                .Concat(skinned.Select(s=>s.sharedMesh)).Where(m=>m).Distinct();
            f.vertices=0; f.triangles=0;
            foreach(var m in meshes)
            {
                f.vertices+=m.vertexCount;
                for(int j=0;j<m.subMeshCount;j++) if(m.GetTopology(j)==MeshTopology.Triangles) f.triangles+=m.GetIndexCount(j)/3;
            }
            if(f.vertices>120000) f.warnings.Add("High vertex count / 高顶点数");
            if(f.materials>16) f.warnings.Add("Many materials / 材质较多");
            if(f.triangles>opt.highTriangles) f.warnings.Add("High poly / 高面数");
            if(f.nodes>250 || f.levels>15) f.warnings.Add("Complex hierarchy / 复杂层级");
        }

        static double Number(Object obj,string key)
        {
            var p=obj.GetType().GetProperty(key);
            return p==null ? -1 : Convert.ToDouble(p.GetValue(obj));
        }

        internal static void Read(FileInfoRow f,Options opt)
        {
            var importer=AssetImporter.GetAtPath(f.path);
            f.bundle=importer ? importer.assetBundleName : "";
            if(!opt.inspectObjects || f.Code || f.Ext=="unity" || f.path.Contains("/StreamingAssets/")) return;
            Object o=AssetDatabase.LoadMainAssetAtPath(f.path);
            if(!o) return;
            if(opt.sampleNative && !Application.isPlaying)
            {
                long n=Profiler.GetRuntimeMemorySizeLong(o); f.native=n>0?n:-1;
            }
            if(o is Texture2D texture) TextureData(f,texture,importer as TextureImporter,opt);
            else if(o is GameObject go)
            {
                Hierarchy(f,go,opt);
                if(importer is ModelImporter model)
                {
                    f.readable=model.isReadable; f.format=model.meshCompression.ToString();
                    if(f.readable) f.warnings.Add("Mesh Read/Write");
                    if(model.importAnimation && model.clipAnimations.Length>0) f.warnings.Add("Review animation clips / 检查动画片段");
                }
            }
            else if(o is AudioClip clip)
            {
                f.duration=clip.length; f.hz=clip.frequency; f.channels=clip.channels; f.audioMode=clip.loadType.ToString();
                if(importer is AudioImporter ai) f.format=ai.defaultSampleSettings.compressionFormat.ToString();
                if(clip.loadType==AudioClipLoadType.DecompressOnLoad) f.memory=(long)clip.samples*clip.channels*4;
                if(f.duration>30 && clip.loadType!=AudioClipLoadType.Streaming) f.warnings.Add("Long audio / 检查流式加载");
                if(f.hz>48000 || f.format=="PCM") f.warnings.Add("Audio rate / PCM");
            }
            else if(o is Material mat)
            {
                f.shader=mat.shader?mat.shader.name:"";
                if(!mat.shader || !mat.shader.isSupported || f.shader=="Hidden/InternalErrorShader") f.warnings.Add("Missing or unsupported Shader");
                f.textures=mat.GetTexturePropertyNames().Count(k=>mat.GetTexture(k)!=null);
            }
            else if(f.type=="VideoClip")
            {
                f.duration=Number(o,"length"); f.fps=Number(o,"frameRate");
                f.width=(int)Number(o,"width"); f.height=(int)Number(o,"height");
                if(f.duration>0) f.bitrate=(long)(f.size*8/f.duration);
                if(f.height>1080 || f.size>100L*1024*1024) f.warnings.Add("Large video / 大视频");
            }
            if(f.type.Contains("Font") && f.size>4*1024*1024) f.warnings.Add("Large font / 大字体");
        }

        // Artifact paths differ by Unity release. Never use the source size as a substitute.
        static readonly Type Experimental=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("UnityEditor.Experimental.AssetDatabaseExperimental")).FirstOrDefault(t=>t!=null);
        static readonly MethodInfo Lookup=Experimental?.GetMethods().FirstOrDefault(m=>m.Name=="LookupArtifact" && m.GetParameters().Length==1);
        static readonly MethodInfo GetPaths=Experimental?.GetMethods().FirstOrDefault(m=>m.Name=="GetArtifactPaths" && m.GetParameters().Length==2);
        internal static long ArtifactBytes(string id)
        {
            if(Lookup==null || GetPaths==null) return -1;
            try
            {
                Type key=Lookup.GetParameters()[0].ParameterType;
                var ctor=key.GetConstructors().FirstOrDefault(c=>c.GetParameters().Length==1 && c.GetParameters()[0].ParameterType==typeof(GUID));
                object k=ctor!=null?ctor.Invoke(new object[]{new GUID(id)}):Activator.CreateInstance(key,new object[]{new GUID(id),null});
                object a=Lookup.Invoke(null,new[]{k});
                object[] args={a,null};
                GetPaths.Invoke(null,args);
                var names=(string[])args[1];
                if(names==null || names.Length==0) return -1;
                return names.Distinct().Sum(n=>new FileInfo(n).Length);
            }
            catch { return -1; }
        }
    }
}
