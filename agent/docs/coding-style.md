# コードの書き方

Frost のコードを書くときの決まり。設計の方針（ディレクトリ構成、データベースの扱いなど）は [policy.md](policy.md) にある。

決まりを足したり変えたりしたら、今のコードも合わせて直す。

## C#

### メソッドの本体

メソッドの本体は、`=>` で書かず、`{ }` のブロックで書く。1 行で済むときも同じ。コンストラクターやローカル関数にも当てはまる。

```csharp
// 書かない
public static string Normalize(string value) => value.ToLowerInvariant();

// 書く
public static string Normalize(string value)
{
    return value.ToLowerInvariant();
}
```

ラムダ式、`switch` 式、値を返すだけのプロパティの `=>` は使ってよい。

### クラスの分け方

- 1 つの小さな処理のためだけのクラスを作らない。共通の処理は、扱う対象でまとめたクラスに置く。たとえば、文字列の長さを数える処理は、`TextLength` のようなクラスを作らず、文字列を扱う `TextUtility` に置く。
- 対象が決まっているときは、似た処理でもクラスを分ける。たとえば、どちらもハッシュを扱うが、パスワードは `PasswordHasher`、トークンは `SecretToken` に分ける。
