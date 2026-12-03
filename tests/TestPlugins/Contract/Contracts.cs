namespace Contract;

/// <summary>假插件和測試（當作主程式）之間的約定。</summary>
public interface IGreeter
{
    string Greet();
}

// 一個組件只能有一個 IGreeter，所以 Faulty 裡其他有問題的情況各用一個約定，測試用 T 挑要測哪一種

public interface IHasTwoClasses;

public interface INeedsArguments;

public interface IHasNoUsableClass;

public interface IHasOneUsableClass;

public interface IHasTwoConstructors;

// 下面幾個，Greeter 裡有正常的實作，用來確認 Faulty 失敗的時候旁邊的插件照常

public interface IThrowsABrokenException;

public interface IThrowsWithoutAMessage;

public interface IThrowsInAStaticConstructor;

public interface IThrowsABrokenExceptionInAStaticConstructor;
