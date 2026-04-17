# ModSharpApiCatalog

Roslyn ベースで ModSharp の公開 API を Markdown カタログに落とすツール。

## 要件
- .NET 10 SDK
- 解析対象のソリューション/プロジェクトが **事前にビルドされていること**
  (Source Generator 出力をカタログに含めるため)

## 使い方

```bash
# ソリューションから
dotnet run --project . -- --solution path/to/app.sln --output ./catalog

# csproj を含むディレクトリから再帰スキャン (ModSharp はこの方式)
dotnet run --project . -- --scan path/to/modsharp --output ./catalog

# 個別 csproj (複数指定可)
dotnet run --project . -- --project a.csproj --project b.csproj --output ./catalog
```

### オプション
| Flag | 説明 |
|---|---|
| `--solution <path>` | `.sln` ファイル |
| `--scan <dir>` | ディレクトリを再帰スキャンして `.csproj` を収集 |
| `--project <path>` | 個別 csproj (繰り返し指定可) |
| `--output <dir>` | **必須**。カタログ出力先 |
| `--source-root <dir>` | 相対パス計算に使う起点 (既定は `--scan` の値) |
| `--config <path>` | YAML 設定 (将来拡張用、現時点で未使用) |

## 出力

```
<output>/
├── _index.md
├── _changelog.md              (2回目以降、差分がある場合のみ)
├── projects/<Project>/_index.md
├── projects/<Project>/namespaces/<Namespace>.md
├── indexes/
│   ├── by-attribute.md
│   ├── by-interface.md
│   ├── entry-points.md
│   └── generated-types.md
└── .meta/
    ├── source-commit
    ├── source-hash
    ├── generated-at           (ISO 8601)
    ├── stats.json
    └── snapshot.json          (差分検出用シグネチャスナップショット)
```

## Source Generator の扱い
- ツールは `project.GetCompilationAsync()` 後、`project.AnalyzerReferences` に含まれる
  Source Generator を `CSharpGeneratorDriver` で明示的に走らせ、生成物を含んだ
  `Compilation` からシンボルを抽出する。
- `.g.cs` / `.Generated.cs` や `[GeneratedCode]` をメタ情報(表示用)として保持する
  が、**除外には使わない**。
- 生成元情報は `catalog/indexes/generated-types.md` に集約される。

## 設計
- DI ベース。各コンポーネントを差し替え可能:
  - `ISolutionLoader` (`MsBuildSolutionLoader`): sln/csproj ロード
  - `ISymbolExtractor` (`RoslynSymbolExtractor`): 公開 API シンボル抽出
  - `ICatalogWriter` (`MarkdownCatalogWriter`): Markdown 出力
  - `IDiffDetector` (`JsonSnapshotDiffDetector`): 前回との差分検出
  - `ICatalogGenerator` (`CatalogGenerator`): 全体オーケストレータ

## 制限事項
- LLM/AI API は一切呼ばない(ローカル Roslyn 解析のみ)
- メソッドボディや実装コードは出力しない(シグネチャのみ)
- `Engine/`, `Loader/`, `proto/`, `docfx/`, `.asset/`, テスト配下は除外
- Source Generator が必要とする参照解決のため、事前の `dotnet build` を推奨
