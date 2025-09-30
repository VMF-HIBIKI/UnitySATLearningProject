
using System;
using System.Diagnostics;
using Unity.Burst;
using UnityNativeHull;

[DebuggerDisplay("TestShape: Id={Id}")]
[BurstCompile]//启用Burst编译器优化此结构体的性能
//IEquatable,IComparable重载equals和CompareTo
public struct TestShape: IEquatable<TestShape> , IComparable<TestShape>
{
    public int Id;

    public NativeHull Hull;

    public bool Equals(TestShape other)
    {
        return Id == other.Id;
    }
    
    public override bool Equals(object obj)
    {
        return obj is TestShape other && other.Equals(this);
    }
    
    public int CompareTo(TestShape other)
    {
        return Id.CompareTo(other.Id);
    }
    
    public override int GetHashCode()
    {
        return Id;
    }
}
