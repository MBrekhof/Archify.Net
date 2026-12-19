namespace App;

public class Store : IStore
{
    public void Save(string name)
    {
        Log(name);
        Log(name, 2);
        System.Console.WriteLine(name);
    }

    static void Log(string text) { }
    static void Log(string text, int times) { }
}
