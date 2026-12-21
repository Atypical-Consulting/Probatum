// The members that return a task: the contract describes the awaited value, and other code can run at each "await".
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public type AsyncPercent = int p where 0 <= p && p <= 100;

public interface IAsyncSource
{
    Task<int> Read(int id)
        requires id >= 0
        ensures result >= id;

    ValueTask<string> Name();

    Task Fail()
        throws InvalidOperationException;
}

public class AsyncCell
{
    public int Value;
    public readonly int Limit;
    public AsyncCell(int limit) ensures Limit == limit { Limit = limit; }
}

public static class Async
{
    public static async Task<int> Twice(IAsyncSource source)
        ensures result >= 3
        ensures result >= 4                               //! PostconditionMightNotHold
    {
        int a = await source.Read(1);
        int b = await source.Read(2).ConfigureAwait(false);
        assert a >= 1 && b >= 2;
        if (a > 1000 || b > 1000)
            return 3;
        return a + b;
    }

    public static async Task<int> BadArgument(IAsyncSource source, int id)
        => await source.Read(id);                         //! PreconditionMightNotHold

    // The type argument decides that the value is not null.
    public static async Task<int> NameLength(IAsyncSource source)
        ensures result >= 0
        => (await source.Name()).Length;

    // The object can change during the "await", even when the member and its callee write nothing.
    public static async Task Changes(IAsyncSource source, AsyncCell cell)
        requires cell.Value == 1
    {
        int before = cell.Value;
        int limit = cell.Limit;
        await source.Read(0);
        assert before == 1;
        assert cell.Limit == limit;
        assert cell.Value == 1;                           //! AssertionMightNotHold
    }

    public static async Task<int> ReadCell(IAsyncSource source, AsyncCell cell)
        ensures result == cell.Value
    {
        await source.Read(0);
        return cell.Value;
    }

    // The postcondition holds when the task ends, not when the caller continues.
    public static async Task Later(IAsyncSource source, AsyncCell cell)
    {
        int x = await ReadCell(source, cell);
        assert x == cell.Value;                           //! AssertionMightNotHold
    }

    // The value of the callee can come from a change that happened during its own "await".
    public static async Task DuringTheCall(IAsyncSource source, AsyncCell cell)
        requires cell.Value == 1
    {
        int x = await ReadCell(source, cell);
        assert x == 1;                                    //! AssertionMightNotHold
    }

    // The new object too: the source could have kept nothing of it, but nothing says so.
    public static async Task Fresh(IAsyncSource source)
    {
        var cell = new AsyncCell(3);
        cell.Value = 5;
        await source.Read(0);
        assert cell.Limit == 3;
        assert cell.Value == 5;                           //! AssertionMightNotHold
    }

    public static async Task Elements(IAsyncSource source, int[] a)
        requires a.Length == 2 && a[0] == 7
    {
        await source.Read(0);
        assert a.Length == 2;
        assert a[0] == 7;                                 //! AssertionMightNotHold
    }

    // The frame is the one of the member: the other code does not extend it.
    public static async Task Writes(IAsyncSource source, int[] a)
        requires a.Length == 2
    {
        await source.Read(0);
        a[1] = 1;                                         //! ModifiesViolation
    }

    // The loop does not know the state of the entry when it waits.
    public static async Task Loop(IAsyncSource source, AsyncCell cell, int n)
        requires cell.Value == 1
    {
        for (int i = 0; i < n; i++)
        {
            int limit = cell.Limit;
            await source.Read(0);
            assert limit == cell.Limit;
        }
        assert cell.Value == 1;                           //! AssertionMightNotHold
    }

    // Before the first "await", and in a loop without "await", the frame is the usual one.
    public static async Task LoopAfter(IAsyncSource source, AsyncCell cell, int n)
        requires cell.Value == 1
    {
        for (int i = 0; i < n; i++) { }
        assert cell.Value == 1;
        await source.Read(0);
        int value = cell.Value;
        for (int i = 0; i < n; i++) { }
        assert cell.Value == value;
        assert cell.Value == old(cell.Value);             //! AssertionMightNotHold
    }

    // An object that is newer than the member can change in a loop.
    public static async Task LoopFresh(IAsyncSource source, int n)
        requires n == 3
    {
        var cell = new AsyncCell(3);
        cell.Value = 0;
        for (int i = 0; i < n; i++)
        {
            cell.Value = 1;
        }
        assert cell.Value == 0;                           //! AssertionMightNotHold
        await source.Read(0);
    }

    // The operands on the left are read before the "await".
    public static async Task<int> Order(IAsyncSource source, AsyncCell cell)
        requires cell.Value == 1
        ensures result == 1
        => cell.Value + 0 * await Zero();

    public static async Task<int> Zero()
        ensures result == 0
        => 0;

    public static async Task<int> Catches(IAsyncSource source, AsyncCell cell)
        requires cell.Value == 1
        ensures result == 1 || result == 2
    {
        try
        {
            await source.Fail();
            return 1;
        }
        catch (InvalidOperationException)
        {
            assert cell.Value == 1;                       //! AssertionMightNotHold
            return 2;
        }
    }

    public static async Task Undeclared(IAsyncSource source)
        => await source.Fail();                           //! UndeclaredException

    public static async Task Declared(IAsyncSource source)
        throws InvalidOperationException
        => await source.Fail();

    public static async Task<AsyncPercent> Subset(int x)
        requires 0 <= x && x <= 200
        => x;                                             //! SubsetConstraintViolation

    public static async Task<int> UsesSubset()
        ensures result <= 100
        => await Subset(3);

    public static async Task<int> Recursive(int n)
        => n <= 0 ? 0 : await Recursive(n);               //! TerminationMightFail

    public static async Task<int> RecursiveOk(int n)
        => n <= 0 ? 0 : await RecursiveOk(n - 1);

    // The iteration over a list fails when other code changes it.
    public static async Task Iteration(IAsyncSource source, int[] items)
    {
        foreach (int item in items)
        {
            await source.Read(0);                         //! NotSupportedInVerifiedCode
        }
    }

    public static async Task NotAwaited(IAsyncSource source)
    {
        Task<int> task = source.Read(0);                  //! NotSupportedInVerifiedCode
        await task;
    }

    public static async Task Discarded(IAsyncSource source)
    {
        source.Read(0);                                   //! NotSupportedInVerifiedCode
    }

    public static async Task Argument(Task task)
    {
        await task;                                       //! NotSupportedInVerifiedCode
    }

    public static async Task Nested(IAsyncSource source)
    {
        await source.Read(await source.Read(0));
    }

    public static Task<int> NotAsync(IAsyncSource source) => source.Read(0);   //! NotSupportedInVerifiedCode

    public static async void NoTask() { }                 //! NotSupportedInVerifiedCode

    public static async Task NoResult()
        ensures result == 0                               //! ResultInVoidMethod
    {
    }

    public static async Task NotFalse(IAsyncSource source, AsyncCell cell)
        requires cell.Value == 1
    {
        await source.Read(0);
        await source.Name();
        assert false;                                     //! AssertionMightNotHold
    }
}

public class AsyncAccount
{
    private int _balance;
    invariant _balance >= 0;

    // The other code sees the object at the "await".
    public async Task Broken(IAsyncSource source)
        modifies this
    {
        _balance = -1;
        await source.Read(0);                             //! InvariantMightNotHoldAtCall
        _balance = 0;
    }

    // Nothing is known of the object after it.
    public async Task Unknown(IAsyncSource source)        //! InvariantMightNotHoldOnExit
    {
        await source.Read(0);
    }

    public async Task Restored(IAsyncSource source, int amount)
        modifies this
    {
        int x = await source.Read(0);
        _balance = x;
    }
}

public class AsyncImplementation : IAsyncSource
{
    public async Task<int> Read(int id) => id;
    public async ValueTask<string> Name() => "a";
    public async Task Fail() { }
}

public class AsyncBadImplementation : IAsyncSource
{
    public async Task<int> Read(int id) => 0;             //! InheritedPostconditionMightNotHold
    public async ValueTask<string> Name() => null;        //! NullForgivingUnproven
    public async Task Fail() => throw new ArgumentException();   //! UndeclaredException
}

public interface IGenericSource<T> { T Get(); }

public class TaskSource : IGenericSource<Task<int>>
{
    public async Task<int> Get() => 0;                    //! NotSupportedInVerifiedCode
}
