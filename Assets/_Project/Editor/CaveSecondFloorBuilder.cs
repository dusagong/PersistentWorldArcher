using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PersistentWorld.Combat;
using PersistentWorld.Networking;
using PersistentWorld.Player;
using PersistentWorld.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace PersistentWorld.Editor
{
    public static class CaveSecondFloorBuilder
    {
        public const string ScenePath = "Assets/_Project/Scenes/CaveFloor2.unity";
        private const string Art = "Assets/_Project/Art/Caves/";
        private const string Tiles = "Assets/_Project/EnvironmentTiles/Caves2/";
        private static readonly HashSet<Vector2Int> floor = new(), water = new(), cavern = new(), rock = new();
        private static readonly List<Vector2[]> shorelines = new();
        private static readonly string[] ZoneNames = { "Water","Upper","Lower","Grotto","Final","Landing","Confluence" };
        private static readonly Vector2[] Centers = { new(-27,-6),new(1,13),new(3,-10),new(2,-20),new(25,12),new(-9,3),new(18,0) };
        private static readonly Vector2[] Sizes = { new(10,12),new(11,9),new(13,8),new(9,6),new(12,10),new(8,8),new(20,20) };
        public static readonly Vector2 Entrance = new(-27,-17);
        public static readonly Rect BridgeDeck = new(-23,2,10,3);
        private static Texture2D atlas;

        [MenuItem("Tools/Persistent World/Dungeon/Build Cave Two Geometry")]
        public static void BuildGeometry() => BuildGeometry(true);

        public static void BuildGeometry(bool capture)
        {
            SafeEdit();
            var setup=EditorSceneManager.GetSceneManagerSetup();
            try
            {
                Directory.CreateDirectory(Tiles); AssetDatabase.Refresh();
                atlas=AssetDatabase.LoadAssetAtPath<Texture2D>(Art+"MainLev2.0.png");
                Scene scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                var root=new GameObject("Cave Two - Underground Lake");
                floor.Clear();water.Clear();cavern.Clear();rock.Clear();shorelines.Clear();
                // Authored cave envelope. Water is a surface inside this cavern, not a hole
                // in the floor that automatically acquires a ring of tall rock walls.
                Polygon(cavern,new(-32,-20),new(-29,-22),new(-24,-22),new(-21,-19),new(-21,-14),new(-24,-11),new(-30,-11),new(-32,-15));
                Polygon(cavern,new(-32,-12),new(-27,-13),new(-23,-11),new(-21,-7),new(-21,1),new(-23,5),new(-23,9),new(-28,10),new(-32,7));
                // The water throat cuts all the way across this connecting shelf. Its banks
                // remain exposed; the bridge alone joins the western and eastern land.
                Polygon(cavern,new(-28,-8),new(-21,-10),new(-16,-8),new(-12,-4),new(-12,7),new(-16,11),new(-24,12),new(-28,8));
                Polygon(cavern,new(-14,-2),new(-10,-5),new(-9,-10),new(-5,-15),new(1,-16),new(9,-16),new(14,-13),new(16,-8),new(22,-7),new(26,-3),new(26,3),new(23,6),new(20,8),new(17,12),new(13,16),new(8,17),new(5,18),new(-2,18),new(-6,16),new(-7,12),new(-11,9),new(-14,7));
                // The optional vein is a side pocket, not another large circular room.
                Polygon(cavern,new(-1,-12),new(5,-12),new(6,-17),new(8,-20),new(7,-22),new(3,-23.2f),new(-2,-22.7f),new(-4,-21),new(-3,-17));
                Polygon(cavern,new(19,0),new(24,0),new(28,4),new(28,8),new(25,11),new(21,9),new(21,5),new(18,3));
                Polygon(cavern,new(18,9),new(21,6),new(28,6),new(32,9),new(32,14),new(29,18),new(23,18),new(20,16),new(18,12));
                // Shorten only the unused shelf behind the unchanged exit portal at (26,23).
                Polygon(cavern,new(23,15),new(28,15),new(29,21),new(30,23),new(28.5f,24.8f),new(24,24.8f),new(22,23));
                // A few deliberate rock masses shape the turns; no per-cell noise or round
                // room generator. All encounter centres and their spawn lanes stay open.
                Polygon(rock,new(-10,13),new(-6,13),new(-5,16),new(-2,17),new(-2,20),new(-10,20));
                Polygon(rock,new(-14,-7),new(-10,-6),new(-8,-8),new(-8,-12),new(-11,-14),new(-15,-12));
                Polygon(rock,new(12,-7),new(13,-4),new(16,-3),new(18,-5),new(17,-8),new(14,-9));
                // Authored interior ridges create a narrow northern gallery and a broad
                // southern collapse apron. Their toes stay outside the encounter lanes.
                Polygon(rock,new(-6,8),new(-3,8),new(-2,10),new(-3,11.5f),new(-5,11),new(-6.5f,10));
                Polygon(rock,new(7,10),new(10,9.5f),new(13,11),new(13,13),new(11,14),new(8,13.5f));
                Polygon(rock,new(-5,-4.5f),new(-1,-5),new(1,-6.5f),new(0,-8),new(-4,-8),new(-6,-6.5f));
                Polygon(rock,new(17,4),new(19,3),new(21,4),new(21,6.5f),new(19.5f,8),new(17.5f,7));
                Polygon(rock,new(29.5f,8),new(33,8),new(33,13),new(31,13),new(29.5f,11));
                // Native bank modules are authored separately from the cavern envelope.
                Shore(new(-23.8f,-12),new(-24,-7),new(-23.7f,-3),new(-23,2),new(-23,5),new(-23.8f,9),new(-22.2f,13),new(-19,13.5f),new(-15.5f,11.5f),new(-13,8),new(-13,5),new(-13,2),new(-12.5f,-1),new(-13.4f,-4.5f),new(-16,-8),new(-19,-12));
                Shore(new(-4.4f,1),new(-4.8f,4),new(-3.3f,6.4f),new(-.8f,7),new(1.5f,6.3f),new(3.5f,8.5f),new(6.5f,8.8f),new(9,7.1f),new(10,4.5f),new(12.5f,2.6f),new(12,0),new(10.2f,-1.8f),new(7.7f,-3.6f),new(4.5f,-3.5f),new(2,-2),new(.3f,-.7f),new(-2,-1.2f));
                floor.UnionWith(cavern);floor.ExceptWith(rock);floor.ExceptWith(water);
                for(int y=4;y<10;y++)for(int x=-46;x<-26;x++)floor.Add(new(x,y));
                ValidateLayout();
                var grid=new GameObject("Cave Two Terrain");grid.transform.SetParent(root.transform,false);grid.AddComponent<Grid>().cellSize=new(.5f,.5f,1);
                Terrain(root.transform,grid.transform);
                Lake(grid.transform);
                Bridge(grid.transform);
                Accents(grid.transform);
                for(int i=0;i<ZoneNames.Length;i++)
                {
                    var zone=new GameObject(ZoneNames[i]).transform;
                    zone.SetParent(root.transform,false);zone.localPosition=Centers[i];
                    EncounterPoints(zone,i);
                }
                Decorate(root.transform);
                var placedGround=grid.GetComponentsInChildren<Tilemap>().First(m=>m.name=="Cave Ground");
                for(int i=0;i<ZoneNames.Length;i++)CaveFloorBuilder.FitEncounterPoints(root.transform.Find(ZoneNames[i]),Sizes[i],placedGround);
                Portal(root.transform,new(-29,-19),"CavePrevious","1층으로 돌아가기 · F");
                Portal(root.transform,new(26,23),"CaveNext","아래층으로 · F");
                BossEntranceDressingBuilder.DressAbyssGate(root.transform);
                var camera=new GameObject("Main Camera").AddComponent<Camera>();camera.tag="MainCamera";camera.orthographic=true;camera.orthographicSize=5.5f;
                camera.backgroundColor=new(.035f,.031f,.035f);camera.clearFlags=CameraClearFlags.SolidColor;camera.transform.position=(Vector3)Entrance+Vector3.back*10;
                var actor=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Networking/CooperativeActor.prefab"));
                actor.transform.position=Entrance;Object.DestroyImmediate(actor.GetComponent<NetworkActorContext>());
                camera.gameObject.AddComponent<CameraFollow>().SetTarget(actor.transform);
                EditorSceneManager.SaveScene(scene,ScenePath);AssetDatabase.SaveAssets();
                if(capture)CaptureGeometry();
                Debug.Log("CAVE_TWO_GEOMETRY_READY walkableCells="+floor.Count+" waterCells="+water.Count);
            }
            finally { if(!Application.isBatchMode)EditorSceneManager.RestoreSceneManagerSetup(setup); }
        }

        private static void SafeEdit()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Leave Play Mode first.");
            for(int i=0;!Application.isBatchMode&&i<SceneManager.sceneCount;i++)
                if(SceneManager.GetSceneAt(i).isDirty||string.IsNullOrEmpty(SceneManager.GetSceneAt(i).path))throw new InvalidOperationException("Save current scenes first; preserving user changes.");
        }
        private static void Polygon(HashSet<Vector2Int> target,params Vector2[] outline)
        {
            int x0=Mathf.FloorToInt(outline.Min(p=>p.x)*2),x1=Mathf.CeilToInt(outline.Max(p=>p.x)*2);
            int y0=Mathf.FloorToInt(outline.Min(p=>p.y)*2),y1=Mathf.CeilToInt(outline.Max(p=>p.y)*2);
            for(int y=y0;y<y1;y++)for(int x=x0;x<x1;x++)
            {
                Vector2 p=new((x+.5f)*.5f,(y+.5f)*.5f);bool inside=false;
                for(int a=0,b=outline.Length-1;a<outline.Length;b=a++)
                    if((outline[a].y>p.y)!=(outline[b].y>p.y)&&p.x<(outline[b].x-outline[a].x)*(p.y-outline[a].y)/(outline[b].y-outline[a].y)+outline[a].x)inside=!inside;
                if(inside)target.Add(new(x,y));
            }
        }
        private static void ValidateLayout()
        {
            Vector2Int Cell(Vector2 p)=>new(Mathf.FloorToInt(p.x*2),Mathf.FloorToInt(p.y*2));
            HashSet<Vector2Int> Reach(bool bridge)
            {
                var pending=new Queue<Vector2Int>();var seen=new HashSet<Vector2Int>();pending.Enqueue(Cell(Entrance));
                while(pending.Count>0)
                {
                    var p=pending.Dequeue();if(!floor.Contains(p)||!seen.Add(p))continue;
                    foreach(var d in new[]{Vector2Int.up,Vector2Int.down,Vector2Int.left,Vector2Int.right})
                    {var q=p+d;if(!bridge&&BridgeDeck.Contains(new Vector2((q.x+.5f)*.5f,(q.y+.5f)*.5f)))continue;if(!seen.Contains(q))pending.Enqueue(q);}
                }
                return seen;
            }
            var connected=Reach(true);var cut=Reach(false);
            for(int i=0;i<Centers.Length;i++)if(!connected.Contains(Cell(Centers[i])))throw new InvalidOperationException("Unreachable encounter: "+ZoneNames[i]);
            if(cut.Contains(Cell(Centers[5]))||cut.Contains(Cell(Centers[4])))throw new InvalidOperationException("Bridge has a ground bypass");
            int centralWater=water.Count(p=>p.x>-16);
            Debug.Log("CAVE_TWO_LAYOUT_OK zones=7 bridgeLength="+BridgeDeck.width+" bridgeWidth="+BridgeDeck.height+" bridgeRemoved=disconnected centralLakeArea="+centralWater*.25f);
        }
        private static Tilemap Map(Transform parent,string name,int order)
        {var o=new GameObject(name);o.transform.SetParent(parent,false);var m=o.AddComponent<Tilemap>();o.AddComponent<TilemapRenderer>().sortingOrder=order;return m;}
        private static Tile Tile(int x,int y,string name,int w=32,int h=32,float pivot=.5f)
        {
            string path=Tiles+name+".asset";var t=AssetDatabase.LoadAssetAtPath<Tile>(path);
            var rect=new Rect(x,atlas.height-y-h,w,h);var pixelPivot=new Vector2(w*.5f,h*pivot);
            if(t!=null&&t.sprite!=null&&t.sprite.texture==atlas&&t.sprite.rect==rect&&(t.sprite.pivot-pixelPivot).sqrMagnitude<.001f)return t;
            if(t==null){t=ScriptableObject.CreateInstance<Tile>();t.name=name;AssetDatabase.CreateAsset(t,path);}
            else if(t.sprite!=null)Object.DestroyImmediate(t.sprite,true);
            t.sprite=Sprite.Create(atlas,rect,new(.5f,pivot),64,0,name.StartsWith("NativeRockV9_")?SpriteMeshType.Tight:SpriteMeshType.FullRect);
            t.sprite.name=name;AssetDatabase.AddObjectToAsset(t.sprite,t);EditorUtility.SetDirty(t);return t;
        }
        private static void Terrain(Transform root,Transform grid)
        {
            var ground=Map(grid,"Cave Ground",-100);var under=Map(grid,"Cave Bedrock",-101);
            var walls=Map(grid,"Cave Walls",-80);var faces=Map(grid,"Cave Wall Faces",-70);
            walls.tileAnchor=faces.tileAnchor=new(.5f,0,0);
            var stones=Enumerable.Range(0,16).Select(i=>Tile(1152+i%4*32,288+i/4*32,"Ground"+i)).ToArray();
            Tile Base(int x,int y)=>stones[(x%4+4)%4+((-y%4+4)%4)*4];
            foreach(var p in floor)ground.SetTile(new(p.x,p.y,0),Base(p.x,p.y));
            bool Open(Vector2Int p)=>cavern.Contains(p)&&!rock.Contains(p);
            // Roof/top-down footprint is separate from the 64px projected front face.
            // A south-facing native facade occupies two solid rows below its roof cell.
            bool Roof(Vector2Int p)=>!Open(p)&&!Open(p+Vector2Int.down)&&!Open(p+Vector2Int.down*2);
            for(int y=-60;y<=56;y++)
            {
                int start=int.MinValue;
                for(int x=-78;x<=78;x++)
                {
                    var p=new Vector2Int(x,y);bool solid=!floor.Contains(p);
                    // Native facades project below their roof footprint. Continue the
                    // ground beneath those transparent toes, but not deep inside roofs.
                    if(!Roof(p)||!Roof(p+Vector2Int.left)||!Roof(p+Vector2Int.right)||!Roof(p+Vector2Int.up))
                        under.SetTile(new(x,y,0),Base(x,y));
                    if(solid&&start==int.MinValue)start=x;
                    if((!solid||x==78)&&start!=int.MinValue)
                    {
                        int end=solid&&x==78?x+1:x;var o=new GameObject("Rock Collision");o.transform.SetParent(root,false);
                        o.transform.localPosition=new((start+end)*.25f,(y+.5f)*.5f,0);o.AddComponent<BoxCollider2D>().size=new((end-start)*.5f,.5f);o.AddComponent<WorldObstacle>();start=int.MinValue;
                    }
                    if(Roof(p))PaintRock(walls,faces,p,Roof);
                }
            }
        }
        private static void PaintRock(Tilemap walls,Tilemap faces,Vector2Int p,Func<Vector2Int,bool> roof)
        {
            bool n=!roof(p+Vector2Int.up),s=!roof(p+Vector2Int.down),w=!roof(p+Vector2Int.left),e=!roof(p+Vector2Int.right);
            int sx=128,sy=480,h=32;float pivot=0;
            var vertical=n?Vector2Int.up:Vector2Int.down;
            var horizontal=w?Vector2Int.left:Vector2Int.right;
            bool LongCornerArm(Vector2Int along,Vector2Int outside)=>Enumerable.Range(1,2).All(i=>roof(p+along*i)&&!roof(p+along*i+outside));
            bool diagonal=(n||s)&&(w||e)&&!(LongCornerArm(-horizontal,vertical)&&LongCornerArm(-vertical,horizontal));
            // Native 45-degree shoulders have a sloping cap and toe. A full rectangular
            // corner on every stair instead creates the repeated hanging pillars.
            if(diagonal){sx=w?320:416;sy=n?448:544;if(s){h=96;pivot=2f/3;}}
            else if(n&&(w||e)){sx=w?64:224;sy=416;}
            else if(s){sx=w?64:e?224:96+(p.x%4+4)%4*32;sy=608;h=96;pivot=2f/3;}
            else if(n){sx=96+(p.x%4+4)%4*32;sy=416;}
            else if(w||e){sx=w?64:224;sy=448+(-p.y%5+5)%5*32;}
            else if(!roof(p+new Vector2Int(1,-1))){sx=0;sy=704;h=96;pivot=2f/3;}
            else if(!roof(p+new Vector2Int(-1,-1))){sx=160;sy=704;h=96;pivot=2f/3;}
            else if(!roof(p+new Vector2Int(1,1))){sx=0;sy=800;}
            else if(!roof(p+new Vector2Int(-1,1))){sx=160;sy=800;}
            var tile=Tile(sx,sy,"NativeRockV9_"+sx+"_"+sy+"_"+h,32,h,pivot);
            (h==96?faces:walls).SetTile(new(p.x,p.y,0),tile);
        }
        private static Vector2[] Curve(Vector2[] points)
        {
            var result=new List<Vector2>();
            for(int i=0;i<points.Length;i++)
            {
                Vector2 a=points[(i+points.Length-1)%points.Length],b=points[i],c=points[(i+1)%points.Length],d=points[(i+2)%points.Length];
                int steps=Mathf.Max(2,Mathf.CeilToInt(Vector2.Distance(b,c)*4));
                for(int j=0;j<steps;j++)
                {float t=j/(float)steps;result.Add(.5f*((2*b)+(-a+c)*t+(2*a-5*b+4*c-d)*t*t+(-a+3*b-3*c+d)*t*t*t));}
            }
            return result.ToArray();
        }
        private static void Shore(params Vector2[] controls)
        {var points=Curve(controls);shorelines.Add(points);Polygon(water,points);}
        private sealed class Surface
        {
            public readonly List<Vector3> vertices=new();public readonly List<Vector2> uv=new();
            public readonly List<Color> colors=new();public readonly List<int> triangles=new();
            public void Polygon(Vector2[] points,Func<Vector2,Vector2> texture,Func<Vector2,Color> color)
            {
                int start=vertices.Count;
                foreach(var p in points){vertices.Add(p);uv.Add(texture(p));colors.Add(color(p));}
                for(int i=1;i<points.Length-1;i++){triangles.Add(start);triangles.Add(start+i);triangles.Add(start+i+1);}
            }
        }
        private static void SaveSurface(Transform parent,string name,Surface data,int order)
        {
            string path=Tiles+name+".asset";var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if(mesh==null){mesh=new Mesh();AssetDatabase.CreateAsset(mesh,path);}else mesh.Clear();
            mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;mesh.SetVertices(data.vertices);mesh.SetUVs(0,data.uv);mesh.SetColors(data.colors);mesh.SetTriangles(data.triangles,0);mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh);
            string materialPath=Tiles+"NativeSurface.mat";var material=AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if(material==null){material=new Material(Shader.Find("Sprites/Default"));material.mainTexture=atlas;AssetDatabase.CreateAsset(material,materialPath);}
            var obj=new GameObject(name);obj.transform.SetParent(parent,false);obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=obj.AddComponent<MeshRenderer>();renderer.sharedMaterial=material;renderer.sortingOrder=order;
        }
        private static bool Inside(Vector2 p,Vector2[] points)
        {
            bool inside=false;
            for(int a=0,b=points.Length-1;a<points.Length;b=a++)if((points[a].y>p.y)!=(points[b].y>p.y)&&p.x<(points[b].x-points[a].x)*(p.y-points[a].y)/(points[b].y-points[a].y)+points[a].x)inside=!inside;
            return inside;
        }
        private static List<int> Triangulate(Vector2[] points)
        {
            var pending=Enumerable.Range(0,points.Length).ToList();var result=new List<int>();
            float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
            float area=0;for(int i=0;i<points.Length;i++)area+=Cross(points[i],points[(i+1)%points.Length]);
            if(area<0)pending.Reverse();
            while(pending.Count>3)
            {
                bool found=false;
                for(int i=0;i<pending.Count;i++)
                {
                    int a=pending[(i+pending.Count-1)%pending.Count],b=pending[i],c=pending[(i+1)%pending.Count];
                    if(Cross(points[b]-points[a],points[c]-points[b])<=.000001f)continue;
                    bool contains=pending.Any(k=>k!=a&&k!=b&&k!=c&&Cross(points[b]-points[a],points[k]-points[a])>=0&&Cross(points[c]-points[b],points[k]-points[b])>=0&&Cross(points[a]-points[c],points[k]-points[c])>=0);
                    if(contains)continue;result.AddRange(new[]{a,b,c});pending.RemoveAt(i);found=true;break;
                }
                if(!found)throw new InvalidOperationException("Authored water contour intersects itself; inspect its control points.");
            }
            result.AddRange(pending);return result;
        }
        private static Vector2[] Clip(Vector2[] input,int axis,float edge,bool greater)
        {
            var result=new List<Vector2>();
            for(int i=0;i<input.Length;i++)
            {
                var a=input[i];var b=input[(i+1)%input.Length];float av=axis==0?a.x:a.y,bv=axis==0?b.x:b.y;
                bool ai=greater?av>=edge:av<=edge,bi=greater?bv>=edge:bv<=edge;
                if(ai)result.Add(a);
                if(ai!=bi)result.Add(Vector2.LerpUnclamped(a,b,(edge-av)/(bv-av)));
            }
            return result.ToArray();
        }
        private static void WaterBody(Surface surface,Vector2[] inner)
        {
            var triangles=Triangulate(inner);
            for(int i=0;i<triangles.Count;i+=3)
            {
                var tri=new[]{inner[triangles[i]],inner[triangles[i+1]],inner[triangles[i+2]]};
                for(int y=Mathf.FloorToInt(tri.Min(p=>p.y)*2);y<=Mathf.FloorToInt(tri.Max(p=>p.y)*2);y++)
                for(int x=Mathf.FloorToInt(tri.Min(p=>p.x)*2);x<=Mathf.FloorToInt(tri.Max(p=>p.x)*2);x++)
                {
                    var poly=Clip(Clip(Clip(Clip(tri,0,x*.5f,true),0,(x+1)*.5f,false),1,y*.5f,true),1,(y+1)*.5f,false);
                    if(poly.Length<3)continue;int sx=1440+(x%3+3)%3*32,sy=1376+(y%2+2)%2*32;
                    surface.Polygon(poly,p=>new((sx+(p.x-x*.5f)*64)/atlas.width,(atlas.height-sy-32+(p.y-y*.5f)*64)/atlas.height),_=>Color.white);
                }
            }
        }
        private static void Lake(Transform grid)
        {
            var surface=new Surface();
            foreach(var outer in shorelines)
            {
                var inner=new Vector2[outer.Length];
                for(int i=0;i<outer.Length;i++)
                {
                    Vector2 tangent=(outer[(i+1)%outer.Length]-outer[(i+outer.Length-1)%outer.Length]).normalized;
                    Vector2 normal=new(-tangent.y,tangent.x);
                    inner[i]=outer[i]-new Vector2(normal.x*.5f,normal.y);
                }
                WaterBody(surface,inner);
                var feather=new Surface();
                for(int i=0;i<outer.Length;i++)
                {
                    int j=(i+1)%outer.Length;Vector2 a=outer[i],b=outer[j],ia=inner[i],ib=inner[j];
                    Vector2 t=(b-a).normalized,n=new(-t.y,t.x);bool horizontal=Mathf.Abs(n.y)>=Mathf.Abs(n.x);
                    float start=horizontal?a.x:a.y,end=horizontal?b.x:b.y;
                    var cuts=new List<float>{0,1};
                    if(Mathf.Abs(end-start)>.0001f)
                        for(int edge=Mathf.FloorToInt(Mathf.Min(start,end)*2)+1;edge*.5f<Mathf.Max(start,end)-.0001f;edge++)cuts.Add((edge*.5f-start)/(end-start));
                    cuts.Sort();
                    for(int k=0;k<cuts.Count-1;k++)
                    {
                        float f=cuts[k],g=cuts[k+1];
                        Vector2 p=Vector2.Lerp(a,b,f),q=Vector2.Lerp(a,b,g),ip=Vector2.Lerp(ia,ib,f),iq=Vector2.Lerp(ia,ib,g);
                        float low=horizontal?Mathf.Min(p.x,q.x):Mathf.Min(p.y,q.y),span=horizontal?Mathf.Abs(q.x-p.x):Mathf.Abs(q.y-p.y);
                        int frame=(Mathf.FloorToInt(low*2)%3+3)%3;
                        float sx=horizontal?1440+frame*32:n.x<0?1408:1536;
                        float sy=horizontal?(n.y>0?1312:1440):1376+frame%2*32;
                        float phase=Mathf.Repeat(low*64+.001f,32);
                        float u0=(sx+phase+.1f)/atlas.width,u1=(sx+Mathf.Min(31.9f,phase+span*64)-.1f)/atlas.width;
                        float vt=(atlas.height-sy-.25f)/atlas.height,vb=(atlas.height-sy-(horizontal?64:32)+.25f)/atlas.height;
                        Vector2 UV(Vector2 v,bool isInner)
                        {
                            if(horizontal)
                            {float u=Mathf.Lerp(u0,u1,(v.x-(isInner?Mathf.Min(ip.x,iq.x):Mathf.Min(p.x,q.x)))/Mathf.Max(.001f,isInner?Mathf.Abs(iq.x-ip.x):span));return new(u,(n.y>0)==isInner?vb:vt);}
                            float vv=(atlas.height-sy-32+phase+(v.y-(isInner?Mathf.Min(ip.y,iq.y):Mathf.Min(p.y,q.y)))*64)/atlas.height;
                            return new((sx+((n.x<0)==isInner?31.75f:.25f))/atlas.width,vv);
                        }
                        int v0=surface.vertices.Count;var points=new[]{p,q,iq,ip};
                        for(int z=0;z<4;z++){surface.vertices.Add(points[z]);surface.uv.Add(UV(points[z],z>=2));surface.colors.Add(Color.white);}
                        surface.triangles.AddRange(new[]{v0,v0+1,v0+2,v0,v0+2,v0+3});
                        Vector2 fp=Vector2.Lerp(p,ip,.65f),fq=Vector2.Lerp(q,iq,.65f);
                        int v=feather.vertices.Count;
                        foreach(var point in new[]{p,q,fq,fp})
                        {feather.vertices.Add(point);int gx=Mathf.FloorToInt(point.x*2),gy=Mathf.FloorToInt(point.y*2);feather.uv.Add(new((1152+(gx%4+4)%4*32+Mathf.Repeat(point.x*64,32))/atlas.width,(atlas.height-288-(((-gy)%4+4)%4)*32-32+Mathf.Repeat(point.y*64,32))/atlas.height));feather.colors.Add(new(1,1,1,feather.vertices.Count-v<=2?1:0));}
                        feather.triangles.AddRange(new[]{v,v+1,v+2,v,v+2,v+3});
                    }
                }
                SaveSurface(grid,"Shore Ground Blend "+shorelines.IndexOf(outer),feather,-93);
            }
            SaveSurface(grid,"Authored Lake Surface",surface,-94);
        }
        private static void Bridge(Transform grid)
        {
            // Crop the continuous inner planks, leaving heavy borders only at the two outer rails.
            // A dedicated grid keeps every source pixel square at native 64 PPU.
            var deckGrid=new GameObject("Bridge Plank Grid");deckGrid.transform.SetParent(grid.parent,false);
            deckGrid.transform.localPosition=new(BridgeDeck.xMin,BridgeDeck.yMin-.125f,0);
            deckGrid.AddComponent<Grid>().cellSize=new(.5f,26f/64,1);
            var bridge=Map(deckGrid.transform,"Timber Bridge",-84);bridge.tileAnchor=new(.5f,0,0);
            int columns=Mathf.RoundToInt(BridgeDeck.width*2);
            for(int y=0;y<8;y++)for(int x=0;x<columns;x++)
            {
                int sx=x==0?1440:x==columns-1?1568:1472+x%3*32;
                bridge.SetTile(new(x,y,0),Tile(sx,1027,"NativeBridgeEndV6_"+sx,32,26,0));
            }
            foreach(float y in new[]{BridgeDeck.yMin-.06f,BridgeDeck.yMax+.06f})
            for(int px=0;px<Mathf.RoundToInt(BridgeDeck.width*64);px+=62)
            {
                int length=Mathf.Min(62,Mathf.RoundToInt(BridgeDeck.width*64)-px);
                string path=Tiles+"NativeBridgeRailV6_"+length+".asset";var rail=AssetDatabase.LoadAssetAtPath<Sprite>(path);
                if(rail==null){rail=Sprite.Create(atlas,new(1484,atlas.height-1118,8,length),new(.5f,.5f),64);AssetDatabase.CreateAsset(rail,path);}
                var o=new GameObject("Bridge Side Timber");o.transform.SetParent(grid,false);o.transform.localPosition=new(BridgeDeck.xMin+(px+length*.5f)/64,y,0);o.transform.localRotation=Quaternion.Euler(0,0,90);var r=o.AddComponent<SpriteRenderer>();r.sprite=rail;r.sortingOrder=-60;
            }
            string pierPath=Tiles+"NativeBridgePier.asset";var pier=AssetDatabase.LoadAssetAtPath<Sprite>(pierPath);
            if(pier==null){pier=Sprite.Create(atlas,new(1484,atlas.height-1118,8,62),new(.5f,0),64);AssetDatabase.CreateAsset(pier,pierPath);}
            foreach(float x in new[]{BridgeDeck.xMin+1,BridgeDeck.center.x,BridgeDeck.xMax-1})
            {var o=new GameObject("Bridge Water Pier");o.transform.SetParent(grid,false);o.transform.localPosition=new(x,BridgeDeck.yMin-1,0);var r=o.AddComponent<SpriteRenderer>();r.sprite=pier;r.sortingOrder=-86;}
        }
        private static void MaterialPatch(Transform grid,string name,int tx,int ty,float opacity,params Vector2[] outline)
        {
            var cells=new HashSet<Vector2Int>();Polygon(cells,outline);var surface=new Surface();
            var bedrock=grid.Find("Cave Bedrock").GetComponent<Tilemap>();
            Color Fade(Vector2 p)
            {
                if(!Inside(p,outline))return new(1,1,1,0);
                float distance=float.MaxValue;
                for(int i=0;i<outline.Length;i++){var a=outline[i];var d=outline[(i+1)%outline.Length]-a;float t=Mathf.Clamp01(Vector2.Dot(p-a,d)/d.sqrMagnitude);distance=Mathf.Min(distance,Vector2.Distance(p,a+d*t));}
                return new(1,1,1,opacity*Mathf.SmoothStep(0,1,distance/2));
            }
            foreach(var p in cells)
            {
                if(!bedrock.HasTile(new Vector3Int(p.x,p.y,0)))continue;
                float x=p.x*.5f,y=p.y*.5f;int sx=tx+(p.x%3+3)%3*32,sy=ty+(p.y%3+3)%3*32;
                surface.Polygon(new[]{new Vector2(x,y),new(x+.5f,y),new(x+.5f,y+.5f),new(x,y+.5f)},v=>new((sx+.25f+(v.x-x)*63)/atlas.width,(atlas.height-sy-31.75f+(v.y-y)*63)/atlas.height),Fade);
            }
            SaveSurface(grid,name,surface,-98);
        }
        private static void Accents(Transform grid)
        {
            MaterialPatch(grid,"Wet western shore",832,1088,.85f,new(-32,-11),new(-24,-12),new(-21,-7),new(-21,8),new(-26,10),new(-31,5));
            MaterialPatch(grid,"Lake shore silt",832,1088,.82f,new(-13,-3),new(-8,-6),new(8,-7),new(17,-4),new(23,0),new(22,6),new(12,11),new(-4,11),new(-12,7));
            MaterialPatch(grid,"Exposed pillar bedrock",1152,864,.8f,new(-8,10),new(-4,9),new(6,10),new(13,12),new(12,17),new(0,18),new(-6,16));
            MaterialPatch(grid,"Rockfall gravel apron",1312,1088,.68f,new(-9,-8),new(-4,-6),new(5,-7),new(13,-9),new(13,-14),new(7,-16),new(-3,-15),new(-8,-12));
            MaterialPatch(grid,"Vein mineral floor",352,1088,.42f,new(-4,-24),new(4,-25),new(8,-22),new(6,-17),new(0,-16),new(-4,-19));
            MaterialPatch(grid,"Blue mineral basin",832,1088,.8f,new(18,8),new(23,5),new(30,7),new(32,13),new(28,18),new(21,17));
        }
        private static Sprite Piece(string name,int x,int y,int w,int h)
        {
            string path=Tiles+name+".asset";var s=AssetDatabase.LoadAssetAtPath<Sprite>(path);if(s!=null)return s;
            var t=AssetDatabase.LoadAssetAtPath<Texture2D>(Art+"decorative.png");
            s=Sprite.Create(t,new(x,t.height-y-h,w,h),new(.5f,0),64,0,SpriteMeshType.FullRect);s.name=name;AssetDatabase.CreateAsset(s,path);return s;
        }
        private static void Prop(Transform root,Sprite sprite,Vector2 p,string label,bool collision=false)
        {
            if(p.x>-6 && p.x<9 && p.y<-21)p.y+=1.3f; // Keep the mineral banks beside the trimmed grotto.
            bool rockArt=sprite.rect.height>=40&&sprite.rect.y>sprite.texture.height-160;
            bool moved=!CaveFloorBuilder.FitsOpenGround(sprite,p,cell=>cavern.Contains(cell)&&!rock.Contains(cell));
            collision|=moved&&rockArt;
            p=CaveFloorBuilder.PlaceOutsideWall(root,sprite,p,cell=>(collision?floor.Contains(cell):cavern.Contains(cell))&&!rock.Contains(cell),collision);
            var o=new GameObject(label);o.transform.SetParent(root,false);o.transform.localPosition=p;
            var r=o.AddComponent<SpriteRenderer>();r.sprite=sprite;r.sortingOrder=10000-Mathf.RoundToInt(p.y*100);o.AddComponent<WorldDepthSort>();
            if(collision){var c=o.AddComponent<BoxCollider2D>();c.size=new(sprite.bounds.size.x*.85f,Mathf.Max(.4f,sprite.bounds.size.y*.65f));c.offset=Vector2.up*c.size.y*.5f;o.AddComponent<WorldObstacle>();}
        }
        private static void Decorate(Transform root)
        {
            var tall=Piece("TallRock",96,50,64,78);var small=Piece("SmallRock",303,80,40,48);
            var cluster=Piece("RockGroup",4,37,84,91);var pillar=Piece("PillarPair",160,60,64,68);
            var low=Piece("LowBoulder",235,77,49,51);var tip=Piece("RockTip",355,103,26,25);
            var reverse=Piece("ReverseTallRock",224,178,64,78);
            var green=Piece("EmeraldCluster",189,610,31,27);var greenSmall=Piece("EmeraldShard",225,576,14,19);
            var greenTall=Piece("EmeraldNeedle",223,576,20,28);var blue=Piece("BlueCrystal",65,610,31,27);
            var blueFan=Piece("BlueFan",32,677,31,27);var blueNeedle=Piece("BlueNeedle",45,576,16,23);
            var moss=Piece("MossStone",41,768,23,18);var rubble=Piece("BrownRubble",131,867,27,23);var tiny=Piece("SmallStone",15,768,17,14);
            void Place(string label,bool solid,params (Sprite art,float x,float y)[] pieces)
            {foreach(var piece in pieces)Prop(root,piece.art,new(piece.x,piece.y),label,solid);}

            // Native sizes and opposite-facing source rocks; no scaled clones or random scatter.
            // Bridge ends are low, leaving the deck and both landing lanes unobstructed.
            Place("Bridge west footing",false,(low,-23.65f,1.2f),(rubble,-24.1f,1.08f),(moss,-23.8f,5.35f));
            Place("Bridge east footing",false,(small,-12.5f,5.15f),(tiny,-12.13f,5.05f),(low,-12.5f,1.05f));
            Place("Western entrance buttress",true,(cluster,-31,-10),(small,-30.35f,-10.3f));
            Place("Western entrance gravel",false,(moss,-30.6f,-10.7f),(tiny,-29.8f,-10.35f),(rubble,-30.1f,-11.05f));
            Place("Wet western shelf",true,(reverse,-31,-2),(low,-30.25f,-2.35f));
            Place("Wet western shelf chips",false,(moss,-30.8f,-2.6f),(tiny,-30.05f,-2.22f),(moss,-30.3f,-3.1f));
            Place("Upper western shore",true,(pillar,-25.15f,7.15f),(small,-24.22f,7.6f));
            Place("Upper western shore pebbles",false,(moss,-25.5f,6.82f),(tip,-24.7f,7.02f),(tiny,-23.9f,7.48f));
            Place("East bridge bank",true,(low,-12.1f,6.5f));
            Place("East bridge bank chips",false,(moss,-12.48f,6.13f),(rubble,-11.55f,6.32f),(tiny,-11.22f,6.1f));
            Place("Waterline sediment pockets",false,(moss,-25.2f,-1.1f),(tiny,-24.8f,-1.3f),(moss,-24.35f,-.55f),
                (tiny,-25.05f,-.36f),(moss,11.8f,-1.2f),(rubble,11.15f,-1.56f),(tiny,11.55f,-2.1f));

            // Different silhouettes for the peninsula and the small water outcrop.
            Place("Peninsula outcrop",false,(pillar,-4.6f,5.2f),(low,-5.35f,4.78f),(tip,-3.88f,5.06f));
            Place("Peninsula water stones",false,(moss,-5.45f,4.35f),(tiny,-4.8f,4.15f),(moss,-4.1f,5.65f));
            Place("Northern shore spur",false,(reverse,1.8f,8.4f),(small,.95f,8.05f),(rubble,2.4f,8.24f));
            Place("Lake rock island",false,(tall,4.2f,2.15f),(low,3.65f,1.72f),(tip,4.8f,1.9f));

            // Landing: one broken ridge toe instead of three equal rock piles.
            Place("Landing ridge toe",true,(pillar,-5.8f,6.25f),(low,-4.7f,6.05f));
            Place("Landing ridge fragments",false,(tip,-6.65f,5.92f),(rubble,-5.5f,5.78f),(tiny,-4.18f,5.72f),
                (moss,-6.15f,6.95f),(rubble,-9.65f,7.65f),(tiny,-9.1f,7.48f));

            // Upper gallery: unequal bays, each with a single dominant vertical silhouette.
            Place("Gallery western pillars",true,(pillar,-5.7f,15.1f),(reverse,-6.4f,13.85f),(low,-4.25f,15.65f));
            Place("Gallery western rubble",false,(tip,-6.67f,13.32f),(tiny,-5.72f,14.55f),(rubble,-4.62f,15.2f));
            Place("Gallery northern bay",true,(tall,6.15f,16.18f),(small,5.3f,15.88f));
            Place("Gallery northern fragments",false,(rubble,6.65f,15.95f),(tip,5.65f,16.65f),(tiny,4.92f,15.55f));
            Place("Gallery eastern shoulder",true,(cluster,10.65f,14.35f),(low,12.08f,13.65f));
            Place("Gallery eastern fragments",false,(tiny,9.75f,14.12f),(tip,11.65f,14.05f),(rubble,12.45f,13.3f));
            Place("Gallery lower ridge",true,(reverse,8.7f,7.55f),(low,7.55f,7.22f),(small,10.15f,7.8f));
            Place("Gallery lower ridge chips",false,(rubble,8.1f,7.02f),(tiny,9.5f,7.05f),(tip,10.8f,7.64f));

            // Confluence: a compact side cluster leaves the room centre and both approaches bare.
            Place("Confluence side outcrop",true,(reverse,15.2f,4.05f),(pillar,16.05f,3.9f),(low,14.45f,3.62f));
            Place("Confluence outcrop mineral",false,(blueNeedle,15.05f,3.63f),(blueFan,14.58f,3.47f),
                (tiny,16.57f,3.38f),(moss,14.2f,3.24f));
            Place("Confluence southern toe",true,(low,21.6f,-4.55f),(small,22.28f,-4.05f));
            Place("Confluence water pockets",false,(moss,13.8f,-1.8f),(tiny,14.23f,-2.02f),(moss,15.05f,-2.9f),
                (rubble,21.15f,-4.1f),(moss,20.7f,-3.55f),(tiny,21.37f,-3.75f));

            // Collapse apron: one loose fan, with varied boulders tapering into small debris.
            Place("Collapse headwall outcrop",true,(reverse,-4.5f,-9.62f),(pillar,-5.23f,-10.1f),(low,-3.5f,-10.02f));
            Place("Collapse headwall chips",false,(tip,-3.85f,-10.43f),(rubble,-4.8f,-10.7f),(tiny,-3.02f,-10.18f));
            Place("Collapse western break",true,(cluster,-5.5f,-14.3f),(small,-6.42f,-13.35f),(low,-4.4f,-14.7f));
            Place("Collapse eastern break",true,(pillar,10.65f,-13.7f),(low,11.65f,-12.62f));
            Place("Collapse broad debris",false,(rubble,-5.8f,-12.65f),(moss,-4.95f,-12.2f),(tip,-5.15f,-13.18f),
                (tiny,-4.2f,-12.55f),(rubble,-3.2f,-11.55f),(tiny,-2.82f,-12.25f),(moss,-2.2f,-11.82f),
                (tiny,-1.45f,-11.5f),(rubble,10.5f,-12.2f),(tip,10.13f,-11.72f),(moss,9.1f,-12.15f),
                (tiny,8.8f,-11.64f),(rubble,7.85f,-12.38f),(tiny,7.35f,-11.88f));

            // Grotto: three mineral pockets, not a necklace around the room perimeter.
            Place("Emerald western foundation",true,(pillar,-2.55f,-22.75f),(low,-1.48f,-23.5f));
            Place("Emerald western growth",false,(green,-2.02f,-23.07f),(greenTall,-2.9f,-22.7f),
                (greenSmall,-1.62f,-23.38f),(greenSmall,-2.18f,-23.6f),(greenTall,-.8f,-23.78f));
            Place("Emerald eastern foundation",true,(reverse,5.78f,-22.45f),(small,6.35f,-21.2f));
            Place("Emerald eastern growth",false,(green,5.26f,-22.74f),(greenTall,6.1f,-21.58f),
                (greenSmall,5.7f,-23.05f),(greenSmall,6.65f,-21.63f),(greenTall,4.85f,-22.52f));
            Place("Emerald entrance crack",true,(low,-1.7f,-17.65f));
            Place("Emerald entrance growth",false,(greenTall,-1.93f,-17.95f),(greenSmall,-1.22f,-17.9f),
                (tiny,-2.3f,-18.25f),(moss,-.95f,-18.4f));
            Place("Emerald seam fragments",false,(greenSmall,-.5f,-23.25f),(tiny,.25f,-23.65f),
                (greenSmall,4.5f,-22.05f),(moss,5.1f,-21.65f),(tiny,4.23f,-22.43f));

            // Final: two major blue outcrops and a smaller rear pocket. The exit lane stays open.
            Place("Blue western foundation",true,(pillar,20.85f,13.85f),(low,21.9f,14.35f));
            Place("Blue western growth",false,(blueFan,20.4f,13.55f),(blue,21.15f,13.54f),
                (blueNeedle,20.72f,13.2f),(blueNeedle,21.72f,14.02f),(tiny,20.18f,13.28f));
            Place("Blue northwest shoulder",true,(reverse,21.95f,16.08f),(small,23.03f,16.7f));
            Place("Blue northwest growth",false,(blue,21.35f,15.73f),(blueNeedle,22.45f,15.87f),
                (blueFan,22.83f,16.3f),(blueNeedle,21.75f,16.43f),(blueNeedle,23.42f,16.42f));
            Place("Blue eastern foundation",true,(tall,28.55f,9.25f),(low,29.15f,10.3f));
            Place("Blue eastern growth",false,(blue,28.1f,8.98f),(blueFan,28.82f,9.85f),
                (blueNeedle,29.43f,10.1f),(blueNeedle,28.46f,9.6f),(tiny,27.78f,9.16f));
            Place("Blue rear pocket",true,(low,28.75f,15.7f),(small,29.5f,14.85f));
            Place("Blue rear growth",false,(blueFan,28.36f,15.4f),(blue,29.03f,15.25f),
                (blueNeedle,29.62f,14.55f),(blueNeedle,28.55f,16.05f),(tiny,29.45f,15.62f));
            Place("Blue scattered mineral chips",false,(blueNeedle,20.95f,12.85f),(tiny,21.6f,13.1f),
                (blueNeedle,27.8f,9.5f),(moss,28.25f,8.56f),(blueNeedle,24.6f,17.15f),
                (tiny,25.17f,17.45f),(blueNeedle,29.08f,14.3f));
        }
        private static void Points(Transform zone,string prefix,Vector2[] positions)
        {for(int i=0;i<positions.Length;i++){var p=new GameObject(prefix+i).transform;p.SetParent(zone,false);p.localPosition=positions[i];}}
        private static void EncounterPoints(Transform zone,int i)
        {
            foreach(Transform child in zone.Cast<Transform>().ToArray())Object.DestroyImmediate(child.gameObject);
            Vector2[] armor=i==1?new[]{new Vector2(-3.8f,-1),new(-1.2f,-1.2f),new(1.3f,-1.2f),new(3.6f,-.6f),new(-3,1),new(0,1),new(3,1)}:
                new[]{new Vector2(-3,-1.8f),new(-.5f,-1.8f),new(2,-1.5f),new(-2.5f,.2f),new(0,.3f),new(2.5f,.5f),new(-.8f,2)};
            if(i==0)armor=new[]{new Vector2(-1,-4.2f),new(-2,-1.2f),new(1.5f,1),new(-2.8f,.5f),new(-.5f,.6f),new(1.8f,-1.8f),new(-2,2)};
            if(i==3)armor=new[]{new Vector2(-2.5f,-1),new(0,-1),new(2.3f,-.8f),new(-1.4f,.8f),new(1.3f,.9f)};
            if(i==5)armor[0]=new(-3.2f,.5f);
            if(i==6)armor=new[]{new Vector2(-6.5f,5),new(-6,-5),new(-1.5f,-1),new(2,0),new(5,5),new(5,-4),new(-3,1.5f),new(1,2.5f),new(3,-2)};
            Points(zone,"Armor",armor);
            Points(zone,"Caster",new[]{new Vector2(2.4f,1.7f),new(-2.4f,1.7f),new(0,2.6f),new(5,1)}.Take(i==2?4:i==1?3:2).ToArray());
            if(i==4)Points(zone,"Hunter",new[]{new Vector2(-3.7f,-3),new(1,-1),new(3.7f,2)});
            if(i==6)Points(zone,"Hunter",new[]{new Vector2(-5.5f,6.5f),new(-5.5f,-6.5f),new(0,3.5f),new(0,-3.5f),new(5,2.5f)});
        }
        private static void Portal(Transform root,Vector2 p,string destination,string prompt)
        {
            var o=new GameObject(destination+" Portal");o.transform.SetParent(root,false);o.transform.localPosition=p;
            var r=o.AddComponent<SpriteRenderer>();r.sprite=AssetDatabase.LoadAssetAtPath<Sprite>("Assets/_Project/Art/Town/Portal.png");r.sortingOrder=50;r.color=new(.55f,.9f,1);
            var c=o.AddComponent<CircleCollider2D>();c.isTrigger=true;c.radius=.8f;o.AddComponent<ScenePortal>().Configure(destination,prompt);
        }
        public static void CaptureGeometry()
        {
            var camera=Object.FindFirstObjectByType<Camera>();var original=camera.transform.position;float size=camera.orthographicSize;
            Directory.CreateDirectory("Library/Validation/CaveFloor2/Geometry");
            foreach(var shot in new[]{("Overview",new Vector2(0,0),29f),("LakeBridge",new Vector2(-18.5f,3.5f),6f),("Landing",Centers[5],5.5f),("Upper",Centers[1],5.5f),("Lower",Centers[2],5.5f),("Grotto",Centers[3],5f),("Confluence",Centers[6],5.5f),("Final",Centers[4],6f)})
            {
                camera.transform.position=(Vector3)shot.Item2+Vector3.back*10;camera.orthographicSize=shot.Item3;
                var rt=new RenderTexture(1440,900,24);var previous=RenderTexture.active;
                camera.targetTexture=rt;camera.Render();RenderTexture.active=rt;
                var image=new Texture2D(1440,900,TextureFormat.RGB24,false);image.ReadPixels(new(0,0,1440,900),0,0);image.Apply();
                File.WriteAllBytes("Library/Validation/CaveFloor2/Geometry/"+shot.Item1+".png",image.EncodeToPNG());
                camera.targetTexture=null;RenderTexture.active=previous;rt.Release();Object.DestroyImmediate(rt);Object.DestroyImmediate(image);
            }
            camera.transform.position=original;camera.orthographicSize=size;
        }
        public static void GeometryBatch(){BuildGeometry();EditorApplication.Exit(0);}
        public static void ConnectAndValidateVisuals(){BuildGeometry();ConnectGameplay();CaveSecondFloorVisualValidation.RunBatch();}
        public static void FinishAndValidateGameplay(){BuildGeometry();ConnectGameplay();CaveSecondFloorValidation.RunBatch();}

        [MenuItem("Tools/Persistent World/Dungeon/Connect Cave Two Gameplay")]
        public static void ConnectGameplay()
        {
            SafeEdit();var setup=EditorSceneManager.GetSceneManagerSetup();
            try
            {
                string actions="Assets/_Project/Resources/Monsters/CaveArmorActions.png";
                var importer=(TextureImporter)AssetImporter.GetAtPath(actions);
                importer.textureType=TextureImporterType.Default;importer.isReadable=true;importer.alphaIsTransparency=true;
                importer.filterMode=FilterMode.Point;importer.mipmapEnabled=false;importer.npotScale=TextureImporterNPOTScale.None;
                importer.textureCompression=TextureImporterCompression.Uncompressed;importer.maxTextureSize=4096;importer.SaveAndReimport();
                var armor=PrefabUtility.LoadPrefabContents("Assets/_Project/Prefabs/Caves/CaveHunter.prefab");
                armor.name="CaveArmor";armor.GetComponent<Health>().Configure(Faction.Enemy,90);
                Object.DestroyImmediate(armor.GetComponent<DashEnemyController>());
                armor.AddComponent<CaveArmorEnemyController>();
                Set(armor.GetComponent<MonsterSpriteAnimator>(),"art",(int)MonsterArt.CaveArmor);
                Set(armor.GetComponent<MonsterSpriteAnimator>(),"height",1.6f);
                var sheet=AssetDatabase.LoadAssetAtPath<Texture2D>(actions);var bounds=SpriteSheetSlicer.FirstFrameBounds(sheet,6,2);
                string previewPath=Tiles+"ArmorPreview.asset";var preview=AssetDatabase.LoadAssetAtPath<Sprite>(previewPath);
                if(preview==null)
                {preview=Sprite.Create(sheet,new(bounds.x,sheet.height-sheet.height/2+bounds.y,bounds.width,bounds.height),new(.5f,.5f),bounds.height/1.6f);AssetDatabase.CreateAsset(preview,previewPath);}
                armor.GetComponent<SpriteRenderer>().sprite=preview;
                var armorPrefab=PrefabUtility.SaveAsPrefabAsset(armor,"Assets/_Project/Prefabs/Caves/CaveArmor.prefab");PrefabUtility.UnloadPrefabContents(armor);
                var caster=PrefabUtility.LoadPrefabContents("Assets/_Project/Prefabs/Caves/CaveCaster.prefab");caster.name="CaveDeepCaster";
                caster.GetComponent<Health>().Configure(Faction.Enemy,32);
                var casterPrefab=PrefabUtility.SaveAsPrefabAsset(caster,"Assets/_Project/Prefabs/Caves/CaveDeepCaster.prefab");PrefabUtility.UnloadPrefabContents(caster);
                Scene source=EditorSceneManager.OpenScene(ScenePath);
                var root=source.GetRootGameObjects().First(o=>o.name.StartsWith("Cave Two"));
                var dungeon=root.GetComponent<CaveDungeonSecondFloor>()??root.AddComponent<CaveDungeonSecondFloor>();
                dungeon.armorPrefab=armorPrefab;dungeon.casterPrefab=casterPrefab;
                dungeon.hunterPrefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Caves/CaveHunter.prefab");
                dungeon.encounterZones=ZoneNames.Select(n=>root.transform.Find(n)).ToArray();dungeon.zoneSizes=Sizes;
                EditorSceneManager.MarkSceneDirty(source);EditorSceneManager.SaveScene(source);
                Scene destination=EditorSceneManager.OpenScene(NetworkGameBuild.ScenePath);
                var world=Object.FindFirstObjectByType<NetworkGameWorld>();int index=(int)GameArea.CaveFloor2;
                Array.Resize(ref world.maps,index+1);Array.Resize(ref world.mapSpawns,index+1);Array.Resize(ref world.mapBackgrounds,index+1);Array.Resize(ref world.mapCameraSizes,index+1);
                if(world.maps[index]==null)world.maps[index]=new GameObject("CaveFloor2 World").transform;
                var map=world.maps[index];foreach(Transform child in map.Cast<Transform>().ToArray())Object.DestroyImmediate(child.gameObject);
                source=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Additive);
                foreach(var o in source.GetRootGameObjects())
                {
                    if(o.GetComponent<Camera>()!=null||o.GetComponent<ArcherController>()!=null)continue;
                    SceneManager.MoveGameObjectToScene(o,destination);o.transform.SetParent(map,false);o.transform.position+=(Vector3)NetworkGameWorld.Origin(GameArea.CaveFloor2);
                }
                EditorSceneManager.CloseScene(source,true);world.mapSpawns[index]=Entrance;world.mapCameraSizes[index]=5.5f;world.mapBackgrounds[index]=new(.035f,.031f,.035f);
                var paths=world.assets.textures.Where(t=>t!=null).Select(AssetDatabase.GetAssetPath)
                    .Concat(AssetDatabase.FindAssets("t:Texture2D",new[]{Art.TrimEnd('/'),"Assets/_Project/Resources/Monsters"}).Select(AssetDatabase.GUIDToAssetPath))
                    .Distinct().OrderBy(p=>p,StringComparer.Ordinal).ToArray();
                world.assets.textures=paths.Select(AssetDatabase.LoadAssetAtPath<Texture2D>).ToArray();world.assets.ids=paths.Select(NetworkGameAssets.IdOf).ToArray();EditorUtility.SetDirty(world.assets);
                EditorSceneManager.MarkSceneDirty(destination);EditorSceneManager.SaveScene(destination);AssetDatabase.SaveAssets();
                Debug.Log("CAVE_TWO_GAMEPLAY_CONNECTED 1F preserved; map, spawn, camera, textures, prefabs ready");
            }
            finally {if(!Application.isBatchMode)EditorSceneManager.RestoreSceneManagerSetup(setup);}
        }
        private static void Set(Object target,string name,int value){var s=new SerializedObject(target);s.FindProperty(name).intValue=value;s.ApplyModifiedPropertiesWithoutUndo();}
        private static void Set(Object target,string name,float value){var s=new SerializedObject(target);s.FindProperty(name).floatValue=value;s.ApplyModifiedPropertiesWithoutUndo();}
    }
}
