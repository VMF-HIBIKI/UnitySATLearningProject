using System;
using System.Collections.Generic;
using System.Linq;
using Common;
using Unity.Collections;
using Unity.Mathematics;
using Unity.VisualScripting;
using UnityEngine;

namespace UnityNativeHull
{
    public class HullFactory
    {
        //详细面结构体
        public struct DetailedFaceDef
        {
            public Vector3 Center;  //面中心点
            public Vector3 Normal; //面法线
            public List<float3> Vertices;//面的顶点列表
            public List<int> Indices;//顶点索引列表
        }
        
        //原生面定义结构体
        public unsafe struct NativeFaceDef
        {
            public int VertexCount;//顶点数量
            public int* Vertices;//顶点指针
            public int HighestIndex;//最高顶点索引（用于优化）
        }
        
        //原生凸包定义结构体
        public unsafe struct NativeHullDef
        {
            public int FaceCount;
            public int VertexCount;
            public NativeArray<float3> VerticesNative;
            public NativeArray<NativeFaceDef> FacesNative;
        }
        
        //多边形周长计算结构
        public struct PolygonPerimeter
        {
            public struct Edge
            {
                public int StartIndex;
                public int EndIndex;
            }
            
            private static readonly List<Edge> OutsideEdges = new List<Edge>();
            //计算多边形的边界周长（即外部边缘的有序列表）
            //参数：
            //  indices:由三角面组成的索引数组
            //返回：
            // 外部边缘列表，按照顺序排序成闭环
            public static List<Edge> CalculatePerimeter(int[] indices)
            {
                //清空全局临时边列表OutsideEdges(存储的是最终的“边界边”,不是三角形内部边)
                OutsideEdges.Clear();
                
                //遍历所有三角形
                for (int i = 0; i < indices.Length - 1; i += 3)
                {
                    int v1 = indices[i];
                    int v2 = indices[i + 1];
                    int v3 = indices[i + 2];
                    
                    //将三角形的三条边尝试加入外部边集合
                    AddOutsideEdge(v1, v2);
                    AddOutsideEdge(v2, v3);
                    AddOutsideEdge(v3, v1);
                }
                //检查这些边是否构成一个连续的闭合边界（顺时针或逆时针）
                for (int i = 0; i < OutsideEdges.Count; i++)
                {
                    var edge = OutsideEdges[i];
                    var nextIdx = i + 1 > OutsideEdges.Count - 1 ? 0 : i + 1;
                    var next = OutsideEdges[nextIdx];
                    //如果当前边的终点不是下个边的起点，说明边界不连续，重构
                    if (edge.EndIndex != next.StartIndex)
                    {
                        return Rebuild();//尝试按照连通方式重新排序边
                    }
                }
                //所有边已经按照顺序闭合，直接返回
                return OutsideEdges;
            }

            private static void AddOutsideEdge(int i1, int i2)
            {
                foreach (var edge in OutsideEdges)
                {
                    if ((edge.StartIndex == i1 && edge.EndIndex == i2) ||
                        (edge.StartIndex == i2 && edge.EndIndex == i1))
                    {
                        //已经存在这条边或其反向边，说明它是两个三角形共享的内部边
                        //将他从外部边集合中移除（最终只保留非共享的“轮廓边"）
                        OutsideEdges.Remove(edge);
                        return;
                    }
                }
                
                OutsideEdges.Add(new Edge{StartIndex = i1, EndIndex = i2});
            }

            private static List<Edge> Rebuild()
            {
                var result = new List<Edge>();
                
                //构建一个从起点索引到终点索引的映射字典
                //用于快速查找给定起点对应的终点
                var map = OutsideEdges.ToDictionary(k => k.StartIndex, v => v.EndIndex);
                //从第一条边的起点开始构建连续边
                var cur = OutsideEdges.First().StartIndex;
                
                //依次构造每一条边，使得他们首尾相连
                for (int i = 0; i < OutsideEdges.Count; i++)
                {
                    var edge = new Edge
                    {
                        StartIndex = cur,
                        EndIndex = map[cur]
                    };
                    
                    //添加到结果集合中
                    result.Add(edge);
                    
                    //将当前终点设置为下一条边的起点，继续连边
                    cur = edge.EndIndex;
                }

                return result;
            }
        }
        
        //根据网格数据创建一个凸包
        //1：根据Mesh顶点与三角形索引信息，计算每个三角形的法线和中心
        //2：顶点去重，合并具有相同法线的三角形为一个大面
        //3:计算每个合并面边界的顶点序列，标记“孤立顶点”并将其剔除
        //4:构造最终的顶点和面数据，传入底层方法生成NativeHull凸包数据结构
        public static unsafe NativeHull CreateFromMesh(Mesh mesh)
        {
            //存储详细面的列表（带有顶点法线信息）
            var faces = new List<DetailedFaceDef>();
            //对网格顶点进行舍入处理，防止浮点数精度导致重复顶点识别失败
            var vertices = mesh.vertices.Select(RoundVertex).ToArray();
            //去掉重复顶点，保留唯一顶点
            var uniqueVertices = vertices.Distinct().ToList();
            //获取网格的三角形索引数组
            var indices = mesh.triangles;
            
            //遍历所有三角形，收集面信息并创建详细面
            for (int i = 0; i < mesh.triangles.Length; i += 3)
            {
                //三角形顶点索引
                var idx1 = i;
                var idx2 = i + 1;
                var idx3 = i + 2;
                
                //根据索引获取三角形顶点的坐标
                Vector3 p1 = vertices[indices[idx1]];
                Vector3 p2 = vertices[indices[idx2]];
                Vector3 p3 = vertices[indices[idx3]];
                
                //计算三角形法线（通过叉乘两个边向量，并归一化）
                var normal = math.normalize(math.cross(p3 - p2, p1 - p2));
                //对法线进行舍入，防止微小误差
                var roundedNormal = RoundVertex(normal);
                
                //创建一个详细面
                faces.Add(new DetailedFaceDef
                {
                    Center = (p1 + p2 + p3) / 3,
                    Normal = roundedNormal,
                    Vertices = new List<float3> { p1, p2, p3 },
                    Indices = new List<int>
                    {
                        uniqueVertices.IndexOf(p1),
                        uniqueVertices.IndexOf(p2),
                        uniqueVertices.IndexOf(p3)
                    }
                });
            }
            
            //创建一个存储最终合并面定义的列表
            var faceDefs = new List<NativeFaceDef>();
            //用来记录“孤立”顶点的索引,这些顶点没有被任何边界连接
            var orphanIndices = new HashSet<int>();
            //先根据法线分组，再根据共享顶点分组，合并具有相同法线和共享顶点的所有面
            var mergedFaces = GroupBySharedVertex(GroupByNormal(faces));
            
            //遍历合并后的每组面
            foreach (var faceGroup in mergedFaces)
            {
                //收集该组所有面中所有顶点的索引，SelectMany会将face.Indices扁平化成一个单一的集合（flat list），而不是一个集合的集合
                var indicesFromMergedFaces = faceGroup.SelectMany(face => face.Indices).ToArray();
                //计算这些顶点形成的多边形的边界轮廓
                var border = PolygonPerimeter.CalculatePerimeter(indicesFromMergedFaces);
                //获取边界顶点的索引列表，提取EndIndex组成新数组
                var borderIndices = border.Select(b => b.EndIndex).ToArray();
                //找出组内顶点索引不在边界的上的顶点，认为他们是孤立点
                //except返回是indicesfrommergedfaces中有但borderIndices没有的元素
                foreach (var idx in indicesFromMergedFaces.Except(borderIndices))
                {
                    orphanIndices.Add(idx);
                }
                //使用栈内存分配边界顶点索引的数组
                var v = stackalloc int[borderIndices.Length];
                int max = 0;
                for (int i = 0; i < borderIndices.Length; i++)
                {
                    var idx = borderIndices[i];
                    if(idx > max)
                        max = idx;
                    v[i] = idx;
                }
                
                faceDefs.Add(new NativeFaceDef
                {
                    HighestIndex = max,
                    VertexCount = borderIndices.Length,
                    Vertices = v
                }); 
            }
            //处理孤立顶点，从唯一顶点列表中删除这些顶点，把孤立顶点索引从大排序到小，逐个处理，倒着删除索引不会乱掉
            //删除不再被使用的孤立顶点，并在所有相关面中修正因删除而发生偏移的顶点索引，确保一致，OrderByDescending从大到小排序
            foreach (var orphanIdx in orphanIndices.OrderByDescending(i=>i))
            {
                //删除孤立顶点
                uniqueVertices.RemoveAt(orphanIdx);
                
                //修正面中顶点索引
                foreach (var face in faceDefs.Where(f=>f.HighestIndex>=orphanIdx))
                {
                    for (int i = 0; i < face.VertexCount; i++)
                    {
                        var faceVertIdx = face.Vertices[i];
                        if (faceVertIdx >= orphanIdx)
                        {
                            face.Vertices[i] = --faceVertIdx;
                        }
                    }
                }
            }

            var result = new NativeHull();
            
            //使用临时原生数组存放面和顶点数据，方便后续调用本地方法构建凸包
            //Allocator.Temp就是告诉Unity分配一段临时使用的原生内存
            using (var faceNative = new NativeArray<NativeFaceDef>(faceDefs.ToArray(),Allocator.Temp))
            using (var vertsNative = new NativeArray<float3>(uniqueVertices.ToArray(),Allocator.Temp))
            {
                NativeHullDef hullDef;
                hullDef.VertexCount = vertsNative.Length;
                hullDef.VerticesNative = vertsNative;
                hullDef.FaceCount = faceNative.Length;
                hullDef.FacesNative = faceNative;

                //调用本地函数根据面定义构建NativeHull
                SetFromFaces(ref result, hullDef);
            }
            
            //标记结果为已创建状态
            result.IsCreate = true;
            //返回最终生成的凸包
            return result;
        }
        
        //根据面定义设置凸包(NativeHull)结构体
        public unsafe static void SetFromFaces(ref NativeHull hull, NativeHullDef def)
        {
            //断言:面数和顶点数必须大于0,确保数据合法
            Debug.Assert(def.FaceCount > 0, "Invalid face count");
            Debug.Assert(def.VertexCount > 0, "Invalid Vertex count");

            //设置顶点数量
            hull.VertexCount = def.VertexCount;

            //将原生顶点数组转换为普通托管数组
            var arr = def.VerticesNative.ToArray();

            //将顶点数据复制到Persistent分配的NativeArray中（长期保留）
            hull.VerticesNative = new NativeArrayNoLeakDetection<float3>(arr, Allocator.Persistent);
            //获取底层指针
            hull.Vertices = (float3*)hull.VerticesNative.GetUnsafePtr();
            
            //设置面的数量
            hull.FaceCount = def.FaceCount;
            //创建面数组,存储所有NativeFace结构
            hull.FacesNative = new NativeArrayNoLeakDetection<NativeFace>(hull.FaceCount, Allocator.Persistent);
            hull.Faces = (NativeFace*)hull.FacesNative.GetUnsafePtr();
            
            //初始化所有面,将其起始边索引Edge设置为 -1 （表示尚未关联边）
            for (int k = 0; k < def.FaceCount; k++)
            {
                NativeFace* f = hull.Faces + k;
                f->Edge = -1;
            }
            
            //为所有面生成平面方程
            CreateFacesPlanes(ref hull,ref def);
            
            //创建边映射表，用于查找边对的共享关系
            var edgeMap = new Dictionary<(int v1,int v2),int>();
            //创建一个临时的半边列表（最大容量预设为10000）
            var edgeList = new NativeHalfEdge[10000];//临时边列表
            
            //遍历所有面
            for (int i = 0; i < def.FaceCount; ++i)
            {
                NativeFaceDef face = def.FacesNative[i];
                int vertCount = face.VertexCount;
                
                Debug.Assert(vertCount>=3);

                int* vertices = face.Vertices;
                
                //当前面包含的所有半边索引列表
                var faceHalfEdges = new List<int>();
                
                //遍历当前面上的每一条边(按顺序组成环）
                for (int j = 0; j < vertCount; j++)
                {
                    int v1 = vertices[j];
                    int v2 = j + 1 < vertCount ? vertices[j + 1] : vertices[0];
                    
                    //检查边是否已经存在（顺序正向）
                    bool edgeFound12 = edgeMap.TryGetValue((v1, v2), out int iter12);
                    //检查反向是否存在
                    bool edgeFound21 = edgeMap.ContainsKey((v2, v1));
                    
                    //正向存在于反向存在需要同步(对称性校验)
                    Debug.Assert(edgeFound12 == edgeFound21, "Invalid face");

                    if (edgeFound12)
                    {
                        //如果边已经存在，说明这是另一边的共享边
                        int e12 = iter12;
                        
                        //如果边还没有绑定过面，则绑定当前面
                        if (edgeList[e12].Face == -1)
                        {
                            edgeList[e12].Face = i;
                        }
                        else
                        {
                            //如果边已经绑定了面，说明两个面试图共享方向相同的边
                            throw new Exception("两个共享边不能有相同顺序的相同顶点");
                        }
                        
                        //如果当前面尚未绑定主边，则绑定
                        if (hull.Faces[i].Edge == -1)
                        {
                            hull.Faces[i].Edge = e12;
                        }
                        
                        //添加这条边索引到当前面的半边序列中
                        faceHalfEdges.Add(e12);
                    }
                    else
                    {
                        //边不存在，需要新建一对半边e12,e21(双向)
                        int e12 = hull.EdgeCount++;
                        int e21 = hull.EdgeCount++;
                        
                        //设置当前面的主边索引
                        if (hull.Faces[i].Edge == -1)
                        {
                            hull.Faces[i].Edge = e12;
                        }
                        
                        faceHalfEdges.Add(e12);
                        
                        //初始化e12(v1->v2)
                        edgeList[e12].Prev = -1;
                        edgeList[e12].Next = -1;
                        edgeList[e12].Twin = e21;
                        edgeList[e12].Face = i;
                        edgeList[e12].Origin = v1;
                        //同理
                        edgeList[e21].Prev = -1;
                        edgeList[e21].Next = -1;
                        edgeList[e21].Twin = e12;
                        edgeList[e21].Face = -1;
                        edgeList[e21].Origin = v2;

                        //添加到映射表，便于查重和匹配
                        edgeMap[(v1, v2)] = e12;
                        edgeMap[(v2, v1)] = e21;
                    }
                }
                
                //连接所有半边，使其形成闭环
                for (int j = 0; j < faceHalfEdges.Count; ++j)
                {
                    int e1 = faceHalfEdges[j];
                    int e2 = j + 1 < faceHalfEdges.Count ? faceHalfEdges[j + 1] : faceHalfEdges[0];
                    
                    edgeList[e1].Next = e2;
                    edgeList[e2].Prev = e1;
                }
            }
            
            //创建最终的边原生数组，大小为EdgeCount,分配到Persistent内存中
            hull.HalfEdgesNative = new NativeArrayNoLeakDetection<NativeHalfEdge>(hull.EdgeCount, Allocator.Persistent);
            
            //将临时边列表拷贝到EdgesNative中
            for (int j = 0; j < hull.EdgeCount; j++)
            {
                hull.HalfEdgesNative[j] = edgeList[j];
            }
            //获取指针
            hull.HalfEdges = (NativeHalfEdge*)hull.HalfEdgesNative.GetUnsafePtr();
        }
        
        //为每个面构建对应的平面方程
        //用于后续碰撞检测中的面裁剪，投影
        public unsafe static void CreateFacesPlanes(ref NativeHull hull, ref NativeHullDef def)
        {
            //创建存储面平面的NativeArray，使用Persistent分配器，确保长期可用
            hull.PlanesNative = new NativeArrayNoLeakDetection<NativePlane>(def.FaceCount, Allocator.Persistent);
            //获取底层指针
            hull.Planes = (NativePlane*)hull.PlanesNative.GetUnsafePtr();
            
            //遍历每个面
            for (int i = 0; i < def.FaceCount; ++i)
            {
                NativeFaceDef face = def.FacesNative[i];
                int vertCount = face.VertexCount;
                
                //一个面必须至少由3个顶点构成
                Debug.Assert(vertCount>=3,"输入网格至少得有3个点");
                
                //获取当前面使用的顶点索引数组
                int* indices = face.Vertices;
                
                //初始化法线和质心（中心点）
                float3 normal = default;
                float3 centroid = default;
                
                //遍历当前面的所有边（首尾相连）用于计算Newell法线
                for (int j = 0; j < vertCount; j++)
                {
                    int i1 = indices[j];
                    int i2 = j + 1 < vertCount? indices[j+1]:indices[0];//闭合闭环

                    float3 v1;
                    float3 v2;
                    
                    //尝试从顶点数组中获取v1,v2
                    try
                    {
                        v1 = def.VerticesNative[i1];
                        v2 = def.VerticesNative[i2];
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine(e);
                        throw;
                    }
                    
                    //用Newell方法累加计算当前面法线
                    normal += Newell(v1, v2);
                    //累加质心
                    centroid += v1;
                }
                
                //平均化质心
                centroid = centroid /vertCount;
                
                //归一化法线方向
                var normalized = math.normalize(normal);
                
                //设置当前的法线和偏移值
                //plane.Normal:面法线
                //plane.Offset:法线和中心点点积（也可以理解为点到原点的距离）
                hull.Planes[i].Normal = normalized;
                hull.Planes[i].Offset = math.dot(centroid, normalized);
                
                //使用Newell方法计算多条边的法线向量
                float3 Newell(float3 a, float3 b)
                {
                    return new float3(
                        (a.y - b.y) * (a.z + b.z),
                        (a.z - b.z) * (a.x + b.x),
                        (a.x - b.x) * (a.y + b.y)
                        );
                }
            }
        }

        //按法线分组
        public static Dictionary<float3, List<DetailedFaceDef>> GroupByNormal(IList<DetailedFaceDef> data)
        {
            var map = new Dictionary<float3, List<DetailedFaceDef>>();
            for (int i = 0; i < data.Count; i++)
            {
                var item = data[i];
                if (!map.TryGetValue(item.Normal, out List<DetailedFaceDef> value))
                {
                    map[item.Normal] = new List<DetailedFaceDef> { item };
                    continue;
                }
                // 如果已存在该法线的分组，直接将当前对象添加到对应的列表中
                value.Add(item);
            }
            return map;
        }
        
        //按共享顶点分组
        //输入参数groupedFaces是一个字典，键是法线方向，值是所有具有该法线的面
        //这些面之前已经按法线归类，这里要进一步把法线相同且有“顶点连接”的面归在一起
        public static List<List<DetailedFaceDef>> GroupBySharedVertex(
            Dictionary<float3, List<DetailedFaceDef>> groupedFaces)
        {
            var result = new List<List<DetailedFaceDef>>();

            foreach (var groupedFace in groupedFaces)
            {
                // 临时存储当前法线组内的“顶点索引集合-面组”映射
                var map = new List<(HashSet<int> Key, List<DetailedFaceDef> Value)>();

                foreach (var face in groupedFace.Value)
                {
                    // 查找：当前面是否与map中已有的面组共享任何顶点索引
                    // 条件：面的顶点索引（face.Indices）中存在任何一个索引在已有组的顶点集合（pair.Key）中
                    var group = map.FirstOrDefault(pair => face.Indices.Any(pair.Key.Contains));
                    if (group.Key != null)
                    {
                        foreach (var idx in face.Indices)
                        {
                            group.Key.Add(idx);
                        }

                        group.Value.Add(face);
                    }
                    else
                    {
                        // 未找到共享顶点的组：创建新组
                        // 新组的顶点集合为当前面的所有顶点索引，面列表包含当前面
                        map.Add((new HashSet<int>(face.Indices),new List<DetailedFaceDef>{face}));
                    }
                }
                result.AddRange(map.Select(group=>group.Value));
            }

            return result;
        }

        public static float3 RoundVertex(Vector3 v)
        {
            return new float3(
                (float)System.Math.Round(v.x, 3),
                (float)System.Math.Round(v.y, 3),
                (float)System.Math.Round(v.z, 3));
        }
    }
}