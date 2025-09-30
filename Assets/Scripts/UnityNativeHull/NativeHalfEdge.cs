using System.Diagnostics;

namespace UnityNativeHull
{
    [DebuggerDisplay("NativeHalfEdge: Origin={Origin},Face={Face},Twin={Twin},[Prev{Prev} Next={Next}]")]
    public struct NativeHalfEdge
    {
        /// <summary>
        /// 面环中上一边的索引
        /// </summary>
        public int Prev;
        
        /// <summary>
        /// 面环中下一个边的索引
        /// </summary>
        public int Next;
        
        /// <summary>
        /// 与当前半边方向相反的 “对偶半边” 的索引
        /// </summary>
        public int Twin;
        
        /// <summary>
        /// 该边所属面的索引
        /// </summary>
        public int Face;
        
        /// <summary>
        /// 该边起点的顶点索引
        /// </summary>
        public int Origin;
    }
}