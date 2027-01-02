// Standalone contract test. Build this file together with FreeIvaPortalView.cs
// and FreeIvaHatchGraph.cs without Unity or KSP. Only the interfaces read by
// the visibility mask are modelled here; camera/projection parity needs live KSP.
using System;
using System.Collections.Generic;
using System.Reflection;
using Soe.Menu;
using UnityEngine;

namespace UnityEngine
{
    class GameObject { public bool activeInHierarchy = true; }
    class Component
    {
        public GameObject gameObject = new GameObject();
        public Transform transform = null;
    }
    class Transform : Component
    {
        public Vector3 position, lossyScale = Vector3.one;
        public Vector3 right = new Vector3(1,0,0), up = new Vector3(0,1,0), forward = new Vector3(0,0,1);
        public Vector3 InverseTransformPoint(Vector3 v) => v - position;
        public MeshRenderer face = new MeshRenderer();
        public T GetComponentInChildren<T>(bool all) where T : class => face as T;
    }
    class Camera : Component
    {
        public bool orthographic, stereoEnabled;
        public View projectionMatrix = new View{m00=1,m11=1,m32=-1};
    }
    struct View { public float m00,m11,m01,m02,m03,m10,m12,m13,m30,m31,m32,m33; }
    struct Vector3
    {
        public float x,y,z;
        public float sqrMagnitude => Dot(this,this);
        public static Vector3 one = new Vector3(1,1,1);
        public Vector3(float a,float b,float c){x=a;y=b;z=c;}
        public static float Dot(Vector3 a,Vector3 b) => a.x*b.x + a.y*b.y + a.z*b.z;
        public static Vector3 operator -(Vector3 a,Vector3 b)=>new Vector3(a.x-b.x,a.y-b.y,a.z-b.z);
    }
    class Renderer : Component
    {
        public bool forceRenderingOff;
        public bool enabled=true;
        public InternalModel parent;
        public T GetComponentInParent<T>() where T:class => parent as T;
    }
    class MeshRenderer : Renderer {}
    class Bounds { public bool inside=true;public bool Contains(Vector3 v)=>inside; }
    static class Debug { public static void LogWarning(string s){} }
    static class Time { public static int frameCount; }
}
class Kerbal {}
class InternalModel : Component
{
    public readonly List<InternalProp> props = new List<InternalProp>();
    public InternalModel(){ transform = new Transform(); }
}
class InternalCamera : Component { public static InternalCamera Instance = new InternalCamera(); }
class InternalModule : Component
{
    public InternalProp internalProp;
    public InternalModel internalModel;
    public int calls;
    public virtual void OnUpdate(){ calls++; }
}
class InternalProp : Component
{
    public string propName;
    public InternalModel internalModel;
    public MeshRenderer item;
    public void GetComponentsInChildren(bool all,List<MeshRenderer> l){l.Clear();l.Add(item);}
}
class Cabin : InternalModule
{
    public List<Gate> Hatches = new List<Gate>();
    public InternalModel SecondaryInternalModel {get;set;}
    public object Centrifuge {get;set;}
    public Bounds ShellColliderBounds=new Bounds();
    public Cabin(){internalModel=new InternalModel();}
    public InternalProp Prop(string name)
    {
        var p=new InternalProp{internalModel=internalModel,propName=name,transform=new Transform(),
            item=new MeshRenderer{parent=internalModel}};
        internalModel.props.Add(p);
        return p;
    }
}
class Gate : InternalModule
{
    public enum State {Closed,Opening,Open,Closing}
    public State CurrentState {get;set;}=State.Open;
    public bool DesiredOpen {get;set;}
    public bool hideDoorWhenConnected;
    public MeshRenderer m_windowRenderer;
    readonly Transform m_doorTransform = new Transform();
    public Transform Door => m_doorTransform;
    public Gate ConnectedHatch {get;set;}
    public Gate(Cabin c,float z)
    {
        internalModel=c.internalModel;
        internalProp=c.Prop("FreeIva_Hatch_Round_Size1");
        internalProp.transform.position=new Vector3(0,0,z);
        c.Hatches.Add(this);
    }
}

internal class TestPortalView
{
    static int checks;
    static void Expect(bool condition,string s)
    {
        if(!condition)throw new Exception("Unexpected mask: "+s);
        checks++;
    }

    static int Main()
    {
        FreeIvaPortalView.Bind(typeof(Cabin),typeof(Gate));
        var rooms=new[]{new Cabin(),new Cabin(),new Cabin()};
        var a=new Gate(rooms[0],1.5f);var b=new Gate(rooms[1],1.5f);
        var c=new Gate(rooms[1],4);var d=new Gate(rooms[2],4);
        a.ConnectedHatch=b;b.ConnectedHatch=a;c.ConnectedHatch=d;d.ConnectedHatch=c;
        var first=rooms[0].Prop("Lever");
        var mid=rooms[1].Prop("Meter");
        var last=rooms[2].Prop("Gauge");
        var other=rooms[2].Prop("AlreadyOff");
        other.item.forceRenderingOff=true;
        var gauge=new InternalModule {internalProp=last,internalModel=rooms[2].internalModel};
        var view=new FreeIvaPortalView();
        var camera=new Camera{gameObject=InternalCamera.Instance.gameObject,transform=new Transform()};
        var external=new Camera{transform=new Transform()};
        Action rebuild=()=>{
            view.Clear();foreach(var x in rooms)view.Add(x);
            view.Finish(typeof(Cabin).GetField("Hatches"),typeof(Gate).GetProperty("ConnectedHatch"),
                typeof(Cabin).GetProperty("SecondaryInternalModel"),typeof(Cabin).GetProperty("Centrifuge"));
        };
        rebuild();
        Action<string,bool> draw=(name,skip)=>{
            Time.frameCount++;
            view.Begin(camera,rooms[0]);
            Expect(!first.item.forceRenderingOff && !mid.item.forceRenderingOff,"current cabin "+name);
            Expect(last.item.forceRenderingOff==skip,name);
            Expect(!c.internalProp.item.forceRenderingOff && !d.internalProp.item.forceRenderingOff,"door "+name);
            view.End(camera);
            Expect(!last.item.forceRenderingOff && other.item.forceRenderingOff,"restore "+name);
        };
        draw("transparent corridor",false);
        c.CurrentState=Gate.State.Closed;
        draw("closed with central porthole",false);
        c.internalProp.transform.position = new Vector3(5,0,4);
        draw("closed with porthole outside view",true);
        Time.frameCount++;
        Expect(view.Defer(gauge,last),"sleep reviewed display");
        c.DesiredOpen=true;view.Begin(camera,rooms[0]);
        Expect(gauge.calls==1 && !last.item.forceRenderingOff,"opened before cull");
        view.End(camera);
        c.DesiredOpen=false;
        c.CurrentState=Gate.State.Closing;draw("closing",false);
        c.CurrentState=Gate.State.Opening;draw("opening",false);
        c.CurrentState=Gate.State.Closed;
        c.Door.gameObject.activeInHierarchy=false;draw("disabled leaf",false);
        c.Door.gameObject.activeInHierarchy=true;
        c.Door.face.forceRenderingOff=true;draw("hidden leaf",false);
        c.Door.face.forceRenderingOff=false;
        c.m_windowRenderer=new MeshRenderer();rebuild();draw("glass",false);
        c.m_windowRenderer=null;
        c.hideDoorWhenConnected=true;rebuild();draw("hidden on docking",false);
        c.hideDoorWhenConnected=false;
        c.internalProp.propName="ModWithOffsetHole";rebuild();draw("unknown portal",false);
        c.internalProp.propName="FreeIva_Hatch_Round_Size1";
        c.internalProp.transform.lossyScale=new Vector3(2,2,2);
        rebuild();draw("scaled",false);
        c.internalProp.transform.lossyScale=Vector3.one;
        d.ConnectedHatch=null;rebuild();draw("stale link",false);
        d.ConnectedHatch=c;
        rooms[2].SecondaryInternalModel=new InternalModel();rebuild();draw("secondary",false);
        rooms[2].SecondaryInternalModel=null;
        rooms[2].Centrifuge=new object();rebuild();draw("rotating",false);
        rooms[2].Centrifuge=null;rebuild();
        camera.orthographic=true;draw("orthographic",false);camera.orthographic=false;
        camera.stereoEnabled=true;draw("VR camera",false);camera.stereoEnabled=false;
        camera.projectionMatrix.m02=.05f;draw("asymmetric",false);camera.projectionMatrix.m02=0;
        rooms[0].ShellColliderBounds.inside=false;draw("in transition",false);rooms[0].ShellColliderBounds.inside=true;
        view.Begin(external,rooms[0]);Expect(!last.item.forceRenderingOff,"ShineFix camera ignored");
        view.Begin(camera,rooms[0]);Expect(last.item.forceRenderingOff,"internal mask live");
        view.Begin(external,rooms[0]);Expect(!last.item.forceRenderingOff,"nested portrait");
        view.Begin(camera,rooms[0]);view.Clear();Expect(!last.item.forceRenderingOff,"disable during capture");
        rebuild();draw("resume",true);
        Time.frameCount++;
        Expect(view.Defer(gauge,last),"queued before topology change");
        view.Clear();Expect(gauge.calls==2,"replay on clear");
        Expect(!view.Defer(gauge,last),"no stale sleep");
        rebuild();draw("cull again",true);
        Time.frameCount+=2;
        Expect(!view.Defer(gauge,last),"camera stalled");
        view.Clear();
        Console.WriteLine("Camera mask assertions: "+checks);
        return 0;
    }
}
