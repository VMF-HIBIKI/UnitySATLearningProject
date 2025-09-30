using System;
using Common;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace UnityNativeHull
{
    public unsafe struct NativeHull : IDisposable
    {
        public int VertexCount;
        public int FaceCount;
        public int EdgeCount;
        
        //跳过泄漏检测注册来加速
        public NativeArrayNoLeakDetection<float3> VerticesNative;
        public NativeArrayNoLeakDetection<NativeFace> FacesNative;
        public NativeArrayNoLeakDetection<NativePlane> PlanesNative;
        public NativeArrayNoLeakDetection<NativeHalfEdge> HalfEdgesNative;
        
        [NativeDisableContainerSafetyRestriction]
        public float3* Vertices;
        
        [NativeDisableContainerSafetyRestriction]
        public NativeFace* Faces;
        
        [NativeDisableContainerSafetyRestriction]
        public NativePlane* Planes;
        
        [NativeDisableContainerSafetyRestriction]
        public NativeHalfEdge* HalfEdges;

        private int _isCreate;//标记结构体是否被创建
        private int _isDispose;//标记该结构体是否以释放

        public bool IsCreate
        {
            get => _isCreate == 1;
            set => _isCreate = value ? 1 : 0;
        }
        
        public bool IsDispose
        {
            get => _isDispose == 1;
            set => _isDispose = value ? 1 : 0;
        }
        
        //判断结构体是否有效
        public bool IsValid => IsCreate && !IsDispose;
        
        //释放内存
        public void Dispose()
        {
            if (_isDispose == 0)
            {
                _isDispose = 1;
                
                if(VerticesNative.IsCreated)
                    VerticesNative.Dispose();
                
                if(FacesNative.IsCreated)
                    FacesNative.Dispose();
                
                if(PlanesNative.IsCreated)
                    PlanesNative.Dispose();
                
                if(HalfEdgesNative.IsCreated)
                    HalfEdgesNative.Dispose();
                
                Vertices = null;
                Faces = null;
                Planes = null;
                HalfEdges = null;
            }
        }
        
        public unsafe NativeFace* GetFacePtr(int index) => Faces + index;
        
        public unsafe NativeHalfEdge* GetEdgePtr(int index) => HalfEdges + index;
        
        public unsafe NativeHalfEdge GetEdge(int index) => HalfEdgesNative[index];

        public unsafe float3 GetVertex(int index) => VerticesNative[index];
        
        public unsafe NativePlane GetPlane(int index) => PlanesNative[index];

        //获取指定方向的支持顶点
        public unsafe float3 GetSupport(float3 direction)
        {
            return Vertices[GetSupportIndex(direction)];
        }

        public unsafe int GetSupportIndex(float3 direction)
        {
            int index = 0;
            float max = math.dot(direction, Vertices[index]);
            for (int i = 1; i < VertexCount; ++i)
            {
                float dot = math.dot(direction, Vertices[i]);
                if (dot > max)
                {
                    index = i;
                    max = dot;
                }
            }

            return index;
        }
        
    }
}