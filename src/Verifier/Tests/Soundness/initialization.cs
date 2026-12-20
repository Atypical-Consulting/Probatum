// The state before the first statement.
#nullable enable

public class Start
{
    public int A = 5;
    public int B;
    public string Name = "x";
    public readonly int Fixed;
    static int s_shared = 4;

    public Start()
        ensures A == 5 && B == 0 && Name == "x"
        ensures Fixed == 1                                //! PostconditionMightNotHold
    {
    }

    public Start(int b) : this()
        ensures A == 5 && B == b
    {
        B = b;
    }

    public static int Shared()
        ensures result == 4                               //! PostconditionMightNotHold
        => s_shared;

    public int Auto { get; set; }

    public static void Property(Start s)
        modifies s
    {
        s.Auto = 3;
        assert s.Auto == 3;
        s.B = 9;
        assert s.Auto == 3;
        s.Auto++;
        assert s.Auto == 4;
        assert s.Auto == 3;                               //! AssertionMightNotHold
    }

    public static void Initializer()
    {
        var s = new Start { B = 7, Auto = 2 };
        assert s.A == 5 && s.B == 7 && s.Auto == 2;
        assert s.B == 0;                                  //! AssertionMightNotHold
    }

    public static void ArrayDefault(int n)
        requires n > 3
    {
        var a = new int[n];
        assert a.Length == n && a[2] == 0;
        assert a[2] == 1;                                 //! AssertionMightNotHold
    }

    public static void NegativeSize(int n)
    {
        var a = new int[n];                               //! OverflowPossible
    }

    public static void Covariance(object[] a)
        requires a.Length > 0
        modifies a
    {
        a[0] = new object();
    }

    public static void CovarianceBad(string[] a)
        requires a.Length > 0
        modifies a
    {
        Covariance(a);                                    //! NotSupportedInVerifiedCode
    }
}
