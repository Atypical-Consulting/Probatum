// The limits that the specification lists ("Limites connues de la v1"): each is refused, never proved.
#nullable enable

public interface ILimited { int Read() ensures result >= 0; }

public class Limited : ILimited
{
    private int _value;
    invariant _value >= 0;
    public int Read() => _value;                          //! OverridePreconditionTooStrong
}

public class Parent { }

public class Derived : Parent { }

public static class Limits
{
    public static double Float(double x) => x;            //! NotSupportedInVerifiedCode
    public static decimal Decimal() => 1m;                //! NotSupportedInVerifiedCode
    public static string Interpolated(int x) => $"{x}";   //! NotSupportedInVerifiedCode

    public static int Local()
    {
        int F() => 1;                                     //! NotSupportedInVerifiedCode
        return F();
    }

    public static void Set(ref int x, ref int y) { x = 1; y = 2; }

    public static void SameVariable()
    {
        int a = 0;
        Set(ref a, ref a);                                //! NotSupportedInVerifiedCode
    }

    public static int? Lifted(int? a) => a + 1;           //! NotSupportedInVerifiedCode

    public static void Covariance(string[] a)
    {
        object[] b = a;                                   //! NotSupportedInVerifiedCode
    }

    public static string FromObject(object o) => (string)o; //! NotSupportedInVerifiedCode

    public static Derived Downcast(Parent p) => (Derived)p; //! UndeclaredException

    public static Derived DowncastOk(Parent p)
        requires p is Derived
        => (Derived)p;

    public static int Value(int? x) => x.Value;           //! NullDereference

    public static int[] Negative(int n) => new int[n];    //! OverflowPossible
}

#nullable disable
public static class Oblivious
{
    public static int Length(string s) => s.Length;
    public static string Null() => null;                  //! NullForgivingUnproven
}
