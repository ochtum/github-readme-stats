# RepoGraphqlUpdater (.NET 10)

GitHub GraphQL API を使ってリポジトリ情報を取得し、Markdown を出力またはファイル更新する CLI です。

## 必要条件
- .NET SDK 10
- `GITHUB_TOKEN` 環境変数

## 実行例
標準出力に Markdown を出す:

```bash
dotnet run --project tools/RepoGraphqlUpdater -- --owner ochtum --repo github-readme-stats
```

README のマーカー間を更新する:

```bash
dotnet run --project tools/RepoGraphqlUpdater -- \
  --owner ochtum \
  --repo github-readme-stats \
  --file README.md \
  --start "<!-- repo-stats:start -->" \
  --end "<!-- repo-stats:end -->"
```

## GitHub Actions での利用例

```yaml
- name: Update README repo stats
  env:
    GITHUB_TOKEN: ${{ secrets.GITHUB_TOKEN }}
  run: |
    dotnet run --project tools/RepoGraphqlUpdater -- \
      --owner ${{ github.repository_owner }} \
      --repo ${{ github.event.repository.name }} \
      --file README.md
```
