Todo Revival は Windows 10 Mobile 1703（最小 OS 10.0.15063.0）向けの UWP To Do クライアントです。todoRevival.sln を開き、Lumia 950 では Debug / ARM / デバイスを選択して実行します。

Debug / ARM の起動時に 0xc0000135 が出る場合、SDK の ARM32 UWP Visual C++ ランタイム不足を確認してください。新しい Visual Studio と共用している SDK では、SDKManifest.xml に ARM の記載があっても、ARM 用 VCLibs パッケージの実体がない場合があります。この状態ではビルドが通っても、起動用 EXE が必要とする VCRUNTIME140_APP.dll を端末へ配布できません。

ソリューションのフォルダーで `powershell -ExecutionPolicy Bypass -File .\Build\Prepare-LumiaRuntime.ps1` を一度実行し、Visual Studio 2017 でソリューションを読み込み直して Debug / ARM をリビルドしてください。スクリプトは Microsoft の VS2017 用配布 URL から固定 SHA256 の MSI・CAB を取得し、MSI を読み取り専用で開いて ARM32 UWP VCLibs だけを Build/LumiaSdk.local に展開します。MSI のインストール処理は実行せず、システム SDK は変更しません。展開先は Git 管理外です。今回作業した PC では準備済みです。

Build/LumiaRuntime.targets が ARM の Debug ビルドでこのローカル SDK を選択します。VCLibs の ARM 依存が生成されない場合はビルドをエラーにして、起動できないパッケージの作成を防ぎます。Debug 用には Microsoft.VCLibs.140.00.Debug と Microsoft.NET.CoreRuntime.1.1 の ARM パッケージが必要です。VS のデバイス配置では生成した依存関係を使います。Device Portal から手動配置する場合は AppPackages 内の Dependencies/ARM にある両方の .appx を依存パッケージとして指定してください。ARM64 用や Desktop 用の VCLibs は使いません。

ビルド後は `powershell -ExecutionPolicy Bypass -File .\Build\Verify-LumiaRuntime.ps1` で、最終 ARM .appx の依存宣言と依存パッケージのアーキテクチャ・バージョン・必須 DLL・対応 OS を確認できます。既定の出力フォルダーを変更した場合は Package / Dependencies 引数で指定します。中間出力の bin/ARM/Debug/AppxManifest.xml だけでは判定せず、Core/AppxManifest.xml または最終 .appx を確認してください。

表示言語は英語・日本語に対応しています。UWP の言語リソースで端末の優先言語を選択し、対応する言語が見つからない場合は既定の英語（en-US）を使います。日本語（ja-JP）を優先する端末では日本語で表示します。言語設定を変更した後はアプリを再起動してください。翻訳は todoRevival/Strings/en-US/Resources.resw と todoRevival/Strings/ja-JP/Resources.resw にあり、画面・アクセシビリティ名・タイル・アプリ側のエラーメッセージに適用します。接続先 API や OS が返すエラーの詳細はそのまま表示します。ユーザーが入力したタスク名・メモ・リスト名は翻訳しません。既存の並べ替え・繰り返しの保存値は保持し、表示名だけを切り替えます。

TickTick 接続

TickTick Web 版のアバター → Settings → Account → API Token で個人用 API トークンを作成し、このアプリの「設定 → TickTick」に入力して接続します。公式仕様: https://developer.ticktick.com/docs/index.html#/openapi （元の公開 Markdown: https://developer.ticktick.com/docs/openapi.md）。各利用者が自分のトークンを設定します。配布ビルドには個人用トークンやクライアントシークレットを含めません。以前の Microsoft クライアント ID のローカル設定ファイルは保持しますが、ビルドでは参照しません。

トークンは Windows PasswordVault に保存します。送信先は HTTPS の api.ticktick.com/open/v1/ に限定し、リダイレクトは追いません。401 の場合は再接続が必要です。サインアウトは端末の TickTick 接続情報を削除します。Web 側のトークン失効操作は別途行ってください。

TickTick の既存プロジェクトをリストとして読み込みます。通常の project 一覧に含まれない Inbox は task/undone の inbox 指定から実際のプロジェクト ID を取得し、task/filter で取り込みます。初回の ID 発見には現在日付の前後7日以内に開始する未完了タスクが必要です。一度発見した ID は保持します。Inbox 取得が200件に達した場合は全件取得を保証できないためエラーを表示します。「タスク」ページの保存先は Inbox です。専用の Todo Revival プロジェクトは作成しません。旧版で既に作成したプロジェクトとその既存・作成結果不明のタスクは通常のリストとして保持し、新しく追加する項目のみ Inbox に送ります。Inbox の ID が取得できない場合は作成を止め、TickTick の Inbox に今日の日付のタスクを置いて同期するよう案内します。閲覧専用・閉じたプロジェクトへの送信はエラーとして保持します。

通信と同期

追加・編集・削除・移動では全リスト・全タスクを取得しません。文字入力など連続操作は約2秒後にまとめて送信します。

| 操作 | TickTick Open API |
| --- | --- |
| タスク作成 | POST task の応答が返すサーバー ID を保存（クライアント指定 ID は送信しない） |
| 名前・メモ・重要度・期限・通知・繰り返し・ステップ編集 | 対象 GET、POST task/{taskId}、対象 GET で確認 |
| 完了 | 対象 GET、POST project/{projectId}/task/{taskId}/complete、対象 GET |
| 未完了に戻す | 対象 GET、POST task/{taskId} の status 更新、対象 GET |
| タスク削除 | DELETE project/{projectId}/task/{taskId} |
| リスト間移動 | 対象 GET、POST task/move、移動先の対象 GET |
| リスト作成・名前変更・絵文字変更・削除 | project または project/{id} の POST / DELETE（名前変更は対象 GET で確認） |

移動は TickTick の専用 API を使い、タスク ID とサーバー側の添付情報を維持します。添付の新規アップロード・表示機能はありません。変更のない優先度、タグ、カスタム繰り返しなどは上書きしません。ステップ配列は対象 GET の値に変更をマージします。同じ項目を同時に編集すると後の更新が優先されることがあります。ETag による排他保証は行いません。

新規タスクは公式の単一作成 API を使用し、応答の id と projectId を保存します。応答が失われた・空だった場合は作成結果不明として保持し、起動・手動同期・自動送信でも同じ作成要求を再送しません。設定の「作成結果が不明な項目を照合」では全体取得後、同じ保存先・同じ名前の既存タスクをユーザーが選択して関連付けます。この照合は新規作成やクラウド項目の削除を行いません。旧版で既に増えた項目は自動削除しません。リスト・ステップの結果不明フラグも一括解除しません。

起動、前景への復帰、前景での5分間隔、または「今すぐ同期」で他端末の変更を取り込みます。復帰から5分未満やダイアログを閉じた直後の全体取得は抑止します。未送信編集があるときは送信を優先します。アプリ停止中のクラウド同期には対応していません。ライブタイル・端末内の予約通知は同期済み情報から更新します。

全体取得は GET project、各 project/{id}/data、POST task/completed を使用します。完了済み履歴は初回に取得し、通常は前回時刻から1日重ねて追加取得します。「今すぐ同期」は過去の完了タスクの編集・削除も再確認します。完了履歴 API の上限200件に達すると期間を分割します。同一の極小期間に200件以上集中するなど取得を保証できない場合は、切り捨てずエラーを表示します。

「今日の予定」は今日の日付・期間と期限切れの未完了タスクを表示します。作成日時・通知日時、旧版のローカル My Day 選択では判定しません。追加は日付を今日にし、取り除くと日付と通知を解除して TickTick に個別送信します。期間指定は開始日から終了日まで表示します。テーマ、並べ替え、完了済み非表示は端末内の設定です。

TickTick の優先度 high を「重要」に対応させます。未編集の low/medium は保持します。期限は日付、通知は絶対日時として保持し、TickTick の相対通知 TRIGGER に変換します。日次・週次・月次・年次の繰り返しを編集でき、未編集のカスタム RRULE を保持します。複数通知・任意の開始日時・タグなどの追加編集 UI はありません。

データの移行

TickTick はトークンごとに別キャッシュを持ち、従来の Microsoft の認証情報・graph-*.json とローカル tasks.json は保持します。Microsoft API への通信はありません。既存のサーバー ID は TickTick に送信しません。トークンを変更すると別キャッシュとして扱います。

接続後、設定の「ローカルのリスト・タスクを取り込む」でオフラインの tasks.json からコピーできます。Microsoft To Do キャッシュ取り込み機能は削除しました。既存の graph-*.json は削除・変更しません。ローカル取り込みでは TickTick 形式以外のカスタム繰り返しはエラーにします。

作成リストの三点メニューから名前変更・削除、タイトル左のボタンから絵文字を選択できます。絵文字は TickTick のリスト名の先頭として同期します。「タスク」の既定背景は赤です。明示的に選んだ色は保持します。

検証

tests/GraphSyncTests/GraphSyncTests.csproj はフォルダー名を維持した TickTick 用 UWP 回帰テストです。通信を模擬 HTTP に置き換えて、個別送信、メタデータ保持、応答喪失、拒否・再送、完了履歴分割、移動、日時と今日の判定、英語・日本語、完了音の実再生、日付ダイアログや自動送信を検証します。実行結果はテストアプリの LocalState/results.txt に出力します。実アカウントとの送受信と Lumia 950 のネットワーク動作は別途確認が必要です。

Microsoft の公式案内では To Do アプリの終了日は2027年6月30日で、サービス・API の終了日は別途案内されます。この日付を API 停止日とは扱いません。https://support.microsoft.com/en-us/planner/to-do-to-planner
PC の右上のピンボタンは UWP のコンパクト オーバーレイで小型の最前面ウィンドウに切り替えます。再度押すと通常表示へ戻ります。Windows.Desktop かつ対応端末でのみ表示し、Lumia では表示しません。「今日の候補」は今日の予定ページのみで表示します。完了音は MediaPlayer で再生し、通常のボタン操作・未完了への切り替え・同期による更新では鳴らしません。

画面とウィンドウ

Windows Phone のステータスバーには端末のアクセント色を使い、ダークテーマでは AccentDark2 に切り替えます。背景は不透明とし、明るい色では黒、それ以外は白で文字を表示します。テーマ変更と OS のアクセント色変更を追従し、StatusBar API がない PC では呼び出しません。Windows Mobile Extension SDK を参照します（TargetPlatformVersion に合わせた版）。

PC の最前面表示では、システムタイトルバーの高さをアプリ全体の上端に確保します。タイトルバーが一時的に隠れていても余白を保ち、通常表示へ戻すと解除します。切り替え時は 360 × 500 の希望サイズを渡します。UWP のサイズ指定は希望値なので、実サイズは画面サイズなど Windows の制約で調整されます。

見出しのレイアウトはサイドバーと詳細欄を除いた本文の幅で切り替えます。本文が狭い場合は操作ボタンと見出しを上下に分け、一覧・入力欄の左右余白も縮めます。ハンバーガーボタンは開閉で上端を揃えます。入力欄のフォーカス色は各入力欄だけに設定し、ダークテーマでは白い背景へ変わらないようにしています。標準の入力・IME・選択・クリア機能は使用します。
コード構成

MainPage.xaml.cs は起動・保存・タスク一覧と基本操作を担当します。画面処理は MainPage.Navigation.cs（ナビゲーション・メニュー）、MainPage.Details.cs（詳細・日付編集）、MainPage.Settings.cs（設定）、MainPage.Account.cs（接続・取り込み・復旧）、MainPage.Layout.cs（レスポンシブ配置）、MainPage.Window.cs（タイトルバー・ステータスバー・入力テーマ）、MainPage.Sound.cs（完了音）、MainPage.Artwork.cs（背景描画）へ分けています。XAML のイベントと画面の状態は同じ MainPage の partial class で共有します。

TickTickClient.cs は認証情報の保管と HTTP 通信、TickTickSync.cs は同期の手順・保存チェックポイント・失敗時の復旧、TickTickTaskMapper.cs は送信 JSON の構築と取得したタスク・ステップの反映を担当します。同期はリスト反映、Inbox の発見、タスク取得、ローカルへの反映、変更の送信に分かれています。チェックリストの送信データを構築するとローカルのステップ ID を予約するため、通信前の保存は同期側で行います。差分判定ではローカル・サーバー・同期済み値を処理内で再利用します。

リファクタリングでは、保存データの形式、API の呼び出し順序、作成結果不明時に再送しない制御を維持しています。変更後も既存の UWP 回帰テストと VS2017 の ARM / x86 ビルドで確認します。