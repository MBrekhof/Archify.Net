using System;
using Vendor.Queue;

namespace App;

public class Service(IStore store, Action done)
{
    public void Run()
    {
        store.Save("a");
        new Store().Save("b");
        done();
        Missing.Call();
        Report();

        void Report() => new Store().Save("c");
    }
}
