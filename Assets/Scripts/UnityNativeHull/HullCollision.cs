using Unity.Mathematics;
using Common;
using Unity.VisualScripting;
using Debug = UnityEngine.Debug;

namespace UnityNativeHull
{
    public struct FaceQueryResult
    {
        public int Index;//面的索引
        public float Distance;//面的距离
    }

    public struct EdgeQueryResult
    {
        public int Index1;//边1的起始顶点索引
        public int Index2;
        public float Distance;
    }
    //表示碰撞信息的结构体
    public struct CollisionInfo
    {
        public bool IsColliding;//是否发生碰撞
        public FaceQueryResult Face1;
        public FaceQueryResult Face2;
        public EdgeQueryResult Edge;
    }
    public class HullCollision
    {
        //获取调试用的碰撞信息
        public static CollisionInfo GetDebugCollisionInfo(RigidTransform transform1, NativeHull hull1,
            RigidTransform transform2, NativeHull hull2)
        {
            CollisionInfo result = default;
            QueryFaceDistance(out result.Face1,transform1, hull1, transform2, hull2);
            QueryFaceDistance(out result.Face2,transform2, hull2, transform1, hull1);
            QueryEdgeDistance(out result.Edge,transform1, hull1, transform2, hull2);
            result.IsColliding = result.Face1.Distance < 0 && result.Face2.Distance < 0 && result.Edge.Distance < 0;
            return result;
        }
        
        //查询两个体之间的面距离，主要是再找分离轴，通过每个面法线（即Plane.Normal)作为潜在的分离轴来进行计算的
        public static unsafe void QueryFaceDistance(out FaceQueryResult result, RigidTransform transform1,
            NativeHull hull1, RigidTransform transform2, NativeHull hull2)
        {
            //在第二个个体局部空间进行计算
            RigidTransform transform = math.mul(math.inverse(transform2), transform1);

            result.Distance = -float.MaxValue;
            result.Index = -1;
            
            //实际上这个for就是再选一组分离轴，挨个算.遍历hull1的每个面，每个面的法线plane.Normal被当做一个分离轴
            for (int i = 0; i < hull1.FaceCount; ++i)
            {
                //获取凸体的平面
                NativePlane plane = transform * hull1.GetPlane(i);
                //找到支撑点，注意是用Hull2调用Hull1面的法线
                //也就是说目的是找到hull2在这个法线反方向最远的点（即最靠近Hull1面的点）
                //GetSupport函数：不断地Dot点乘内法线，值最大的就是最近的,返回点的坐标（注意传入方向为负的话最大值是一个负数，所以一定是最近的）
                float3 support = hull2.GetSupport(-plane.Normal);
                
                //计算面到支撑点的距离，法线就当做是分离轴
                float distance = plane.Distance(support);
                
                //distance>0时说明support点在平面的法向量指向的一侧，说明轴存在投影间隙，分离轴存在
                //distance<=0说明support点在平面的法向量指向的另一侧或在平面上，因为法线是指向外部的，所以>0时说明存在投影间隙
                if (distance > result.Distance)
                {
                    result.Distance = distance;
                    result.Index = i;
                }
            }
            
        }

        public static unsafe void QueryEdgeDistance(out EdgeQueryResult result, RigidTransform transform1,
            NativeHull hull1, RigidTransform transform2, NativeHull hull2)
        {
            RigidTransform transform = math.mul(math.inverse(transform2), transform1);
            
            float3 C1 = transform.pos; 

            result.Distance = -float.MaxValue;
            result.Index1 = -1;
            result.Index2 = -1;

            for (int i = 0; i < hull1.EdgeCount; i += 2)
            {
                NativeHalfEdge* edge1 = hull1.GetEdgePtr(i);
                NativeHalfEdge* twin1 = hull1.GetEdgePtr(i+1);
                
                Debug.Assert(edge1->Twin == i+1 && twin1->Twin == i);

                float3 P1 = math.transform(transform, hull1.GetVertex(edge1->Origin));
                float3 Q1 = math.transform(transform, hull1.GetVertex(twin1->Origin));
                float3 E1 = Q1 - P1;
                
                //边没有法线，但是边属于的面是有法线的，而且两个半边分别属于两个面
                float3 U1 = math.rotate(transform, hull1.GetPlane(edge1->Face).Normal);
                float3 V1 = math.rotate(transform, hull1.GetPlane(twin1->Face).Normal);

                for (int j = 0; j < hull2.EdgeCount; j += 2)
                {
                    NativeHalfEdge* edge2 = hull2.GetEdgePtr(j);
                    NativeHalfEdge* twin2 = hull2.GetEdgePtr(j+1);
                    
                    Debug.Assert(edge2->Twin == j+1 && twin2->Twin == j);

                    float3 P2 = math.transform(transform, hull2.GetVertex(edge2->Origin));
                    float3 Q2 = math.transform(transform, hull2.GetVertex(twin2->Origin));
                    float3 E2 = Q2 - P2;

                    float3 U2 = math.rotate(transform, hull2.GetPlane(edge2->Face).Normal);
                    float3 V2 = math.rotate(transform, hull2.GetPlane(twin2->Face).Normal);
					//假设： hull2固定在原点（相对坐标系原点）。 hull1在相对坐标系中向右移动（E1方向向右）。
					//从差集A⊖B的角度看：hull1向右移动，等价于差集A⊖B向左扩张（因为A⊖B = A相对于B的位置）。
					//此时，若要描述差集扩张的方向，需要用-E1（向左），而非E1（向右）
                    if (IsMinkowskiFace(U1, V1, -E1, -U2, -V2, -E2))// “两条边是否构成差集的支撑面”，而支撑面的方向需要满足 “指向差集外部” 的约束
                    {
                        float distance = Project(P1, E1, P2, E2, C1);
                        if (distance > result.Distance)
                        {
                            result.Index1 = i;
                            result.Index2 = j;
                            result.Distance = distance;
                        }
                        
                    }
                }
                
                
            }
        }
		
		//凸多面体的支撑面必然通过其边界元素（顶点、棱边、面）；
		//棱边作为两个面的交线，其所在的平面是多面体边界的 “过渡面”，在闵可夫斯基差中，这类平面很可能成为差集的支撑面（分隔原点和差集）。
		//支撑面的本质是 “凸体在某一方向上的极端边界”，而支撑面的法线方向恰好是这个 “极端方向”
		//IsMinkowskiFace方法验证的正是 “两条棱边构成的支撑面是否为闵可夫斯基差A⊖B的边界”,两个极端方向构成的平面也是潜在支撑面
        //判断两个边在 Gauss 球上是否构成 Minkowski 差的一面
        public static bool IsMinkowskiFace(float3 A, float3 B, float3 B_x_A, float3 C, float3 D, float3 D_x_C)
        {
            float CBA = math.dot(C, B_x_A);
            float DBA = math.dot(D, B_x_A);
            float ADC = math.dot(A,D_x_C);
            float BDC = math.dot(B, D_x_C);
            
            //在差空间 A⊖B 中，原点位于四面体内部当且仅当所有四个支撑面的外指法线与原点→面心的向量点积为正。
            //对一条潜在支撑棱而言，它必须同时满足：
            //两条边几何交叉（已由前两条 <0 保证）；
            //两条边各自所属的两对法线在对方边方向上的投影异号，使得在 E1 方向上，原点被 U2 与 V2 一正一反地“夹”住；
            //在 E2 方向上，原点被 U1 与 V1 一正一反地“夹”住。
            //第三个和第六个参数是某条边的方向向量，而点积CBA,DBA这些实际上表示的是BA这个方向向量在C与D平面的正面还是后面
            //两者的乘积<0则说明,C,D两个方向向量穿过BA轴的正反面，说明CD轴穿过BA轴
            //条件3说明这两个轴交叉形成的面（他们交叉形成的面一定在）的法向量指向闵可夫斯基差外部
            return CBA * DBA < 0 &&
                   ADC * BDC < 0 &&
                   CBA * BDC> 0;//这个条件的核心作用是确保两个潜在支撑面的法向量（B×A和D×C）在 “指向差集外部” 这一约束上保持一致
        }
        
        //返回在（E1 X E2）分离轴上，第二个边相对第一个边的投影距离
        //正说明有间隙，负说明重叠，若返回极小值，则两边近似平行，不适合作为分离轴
        public static float Project(float3 P1, float3 E1, float3 P2, float3 E2, float3 C1)
        {
            float3 E1_X_E2 = math.cross(E1, E2);

            //判断是否平行
            float kTol = 0.005f;
            float L = math.length(E1_X_E2);

            if (L < kTol * math.sqrt(math.lengthsq(E1) * math.lengthsq(E2)))
            {
                return -float.MaxValue;//说明分离轴无效
            }
            
            //N为分离轴向量
            float3 N = (1/L) * E1_X_E2;
            
            //确保分离轴方向从第一个物体指向第二个物体
            if (math.dot(N, P1 - C1) < 0)
            {
                N = -N;
            }
            
            //返回第二条边到第一条边的距离在分离轴方向上的投影
            return math.dot(N, P2 - P1);
        }
    }
}