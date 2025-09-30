using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using Common;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityNativeHull;
using Debug = UnityEngine.Debug;


#if UNITY_EDITOR
using UnityEditor;
#endif

[ExecuteInEditMode]//在编辑器模式下运行
public class HullTester : MonoBehaviour
{
    public List<Transform> Transforms;//要测试的节点列表

    public DebugHullFlags HullDrawingOptions = DebugHullFlags.Outline;//凸包绘制选项
    
    [Header("可视化选项")]
    public bool DrawIsCollided;//绘制碰撞状态
    public bool DrawIntersection;//绘制相交区域

    [Header("控制台日志")] 
    public bool LogContact;//记录接触日志

    private Dictionary<int, TestShape> Hulls; //凸包字典（key:ID,Value:TestShape实例）

    private void Update()
    {
        HandleTransformChanged();
        HandleHullCollisions();
    }
    //处理碰撞
    private void HandleHullCollisions()
    {
        for (int i = 0; i < Transforms.Count; i++)
        {
            var tA = Transforms[i];
            if (tA == null)
                continue;
            
            //获取凸包和节点信息
            var hullA = Hulls[tA.GetInstanceID()].Hull;
            //RigidTransform是unity.Mathematics下的高性能结构体
            var transformA = new RigidTransform(tA.rotation, tA.position);
            
            HullDrawingUtility.DrawDebugHull(hullA,transformA,HullDrawingOptions);
            //与其他物体的碰撞检测
            for (int j = i+1; j < Transforms.Count; j++)
            {
                var tB = Transforms[j];
                if(tB == null)
                    continue;
                
                if(!tA.hasChanged && !tB.hasChanged)
                    continue;
                
                var hullB = Hulls[tB.GetInstanceID()].Hull;
                var transformB = new RigidTransform(tB.rotation, tB.position);
                
                //绘制碰撞信息
                DrawHullCollision(tA.gameObject,tB.gameObject,transformA,hullA,transformB,hullB);
            }
        }
        
    }
    
    //绘制凸包信息
    public void DrawHullCollision(GameObject a, GameObject b, RigidTransform t1, NativeHull hull1, RigidTransform t2,
        NativeHull hull2)
    {
        var collision = HullCollision.GetDebugCollisionInfo(t1, hull1, t2, hull2);
        if (collision.IsColliding)
        {
            if (LogContact)
            {
                var sw1 = Stopwatch.StartNew();
                var temp = new NativeManifold(Allocator.Persistent);
                var normalResult = HullIntersection.NativeHullHullContact(ref temp,t1,hull1,t2,hull2);
                sw1.Stop();
                temp.Dispose();

                var sw2 = Stopwatch.StartNew();
                var burstResult = HullOperations.TryGetContact.Invoke(out NativeManifold manifold,t1,hull1,t2,hull2);
                sw2.Stop();

                if (LogContact)
                {
                    Debug.Log($"'{a.name}'与'{b.name}'的接触计算耗时：{sw1.Elapsed.TotalMilliseconds:N4}ms(普通)，{sw2.Elapsed.TotalMilliseconds:N4}ms(burst)");
                }
            }

            if (DrawIntersection)
            {
                HullIntersection.DrawNativeHullHullIntersection(t1, hull1, t2, hull2);
            }
            if (DrawIsCollided)
            {
                DebugDrawer.DrawSphere(t1.pos,0.1f,UnityColors.GhostDodgerBlue);
                DebugDrawer.DrawSphere(t2.pos,0.1f,UnityColors.GhostDodgerBlue);
            }
        }
    }
    
    //处理Transform
    private void HandleTransformChanged()
    {
        var transforms = Transforms.ToList().Distinct().Where(t => t.gameObject.activeSelf).ToList();
        var newTransformFound = false;
        var transformCount = 0;

        if (Hulls != null)
        {
            for (var i = 0; i < transforms.Count; i++)
            {
                var t = transforms[i];
                if(t==null)
                    continue;

                transformCount++;
                var foundNewHull = !Hulls.ContainsKey(t.GetInstanceID());
                if (foundNewHull)
                {
                    newTransformFound = true;
                    break;
                }
            }
            
            if(!newTransformFound && transformCount == Hulls.Count)
                return;
        }
        
        Debug.Log("重建对象");
        EnsureDestroyed();

        Hulls = transforms.Where(t => t != null).ToDictionary(k => k.GetInstanceID(), CreatShape);
        
        //强制重新绘制场景
        SceneView.RepaintAll();
    }

    private TestShape CreatShape(Transform inTransform)
    {
        var hull = CreateHull(inTransform);
        
        return new TestShape()
        {
            Id = inTransform.GetInstanceID(),
            Hull = hull,
        };
    }

    private NativeHull CreateHull(Transform inTransform)
    {
        var collider = inTransform.GetComponent<Collider>();
        if (collider is MeshCollider meshCollider)
        {
            return HullFactory.CreateFromMesh(meshCollider.sharedMesh);
        }

        var mf = inTransform.GetComponent<MeshFilter>();
        if (mf != null && mf.sharedMesh != null)
        {
            return HullFactory.CreateFromMesh(mf.sharedMesh);
        }

        throw new InvalidOperationException($"无法从游戏对象'{inTransform?.name}'创建凸包");
    }

    private void OnDisable()
    {
        EnsureDestroyed();
    }

    private void OnDestroy()
    {
        EnsureDestroyed();
    }
    
    private void EnsureDestroyed()
    {
        if(Hulls == null)
            return;

        foreach (var kvp in Hulls)
        {
            if (kvp.Value.Hull.IsValid)
            {
                kvp.Value.Hull.Dispose();
            }
        }
        
        Hulls.Clear();
    }
}