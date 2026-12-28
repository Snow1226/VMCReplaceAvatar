# VMC Replace Avatar
VRCアバターから揺れものをImitatedPhysicsに変換し出力したアバターデータを読み込み、  
VRMと置き換えるVMCMod  
BeatSaber用アバターとして使用することを想定しています。  
  
## 必要なもの
・VirtualMotion Capture (ModはFANBOX支援版限定の機能です）  
[https://vmc.info/](https://vmc.info/)  

・基準となるVRM（任意）
VRMを先に読み込む場合は、アバターと同じ素体のVRMを使用してください。未ロードの場合は .avatar からトラッキング用のVRM 1.0をメモリ内に生成します。

・AvatarExporter(アバターデータ出力用)  
[PhysicsConverter](https://github.com/Snow1226/PhysicsConverter)

・VMC Sport（VMCMod）  
[https://github.com/Snow1226/VMCSpout](https://github.com/Snow1226/VMCSpout)  

## 導入方法  
[Release](https://github.com/Snow1226/VMCReplaceAvatar/releases)ページよりダウンロードし、  
Zipファイルの中身をフォルダごとVirtualMotionCaptureのフォルダに上書きで入れてください。  

## 使い方  
Avatar Changeボタンを押して、事前にVRC用Projectから出力したアバターをロードしてください。  
※現状キャリブレーション前に呼び出さないと位置が正常になりません。  

### Expression パネル
VMC 画面の円形メニューは **Expression / Setting** の2項目から始まります。手元のメニューでは Calibration と Load Avatar も使えます。Back で前の階層に戻ります。

**Expression パネル → Controller gestures** は初期状態で ON です。VMC の SteamVR 入力と左右入れ替え設定を使い、ImitatedDescriptor に GestureLeft / GestureRight（0〜7）と GestureLeftWeight / GestureRightWeight（トリガーの引き量 0〜1）を送ります。Hand Adjust やキャリブレーションとは独立して動作します。切断時はその手を Neutral に戻します。

- Quest / Touch 系はグリップ、トリガー接触・引き量、スティックやボタンへの親指の接触で判定します。[VRChat の操作表](https://docs.vrchat.com/docs/touch)に基づきます。
- Index など指の実測値がある場合は 5 本の指の曲げ具合を優先します。
- VIVE Wand 用の独自割り当てはグリップで Fist、パッド上で Open、左上で Victory、右上で Rock、左で Point、右で Gun、下で ThumbsUp です。中央・非接触は Neutral、トリガーを引くと Point です。

SteamVR のバインドと、[Gesture パラメータ](https://creators.vrchat.com/avatars/animator-parameters/)を使用するアバター側のアニメーションが必要です。表情に反映したい場合、同期対象の顔は Use Face Sync を OFF にしてください。

**Setting → Hand Adjust → Adjust** は初期状態では OFF です。ON にすると、SteamVR で追跡できる側の上腕・前腕の角度転写を止め、左右それぞれの指の付け根（親指を含む近位ボーンの平均位置）がコントローラの原点に届くように腕を曲げます。付け根ボーンがない場合は手首を使います。手首のひねりの 50% を前腕、25% を上腕の軸回転に反映します。肘は VRM の曲げ方向を参考にし、届かないときは骨の長さを変えずに目標に向けて腕を伸ばします。手首の向きは外部 VRM の有無にかかわらず、SteamVR の回転と .avatar の初期姿勢、Rotation 補正から求めます。コントローラの前方を中指の付け根方向、上方を親指側に合わせます。指は VRM の手首に対する相対的な動きを反映します。

**Hand Adjust → Left Hand / Right Hand → X / Y / Z** では、各コントローラのローカル軸に沿って手の目標位置を −20〜＋20 cm 調整できます。ダイヤルの中央が 0 cm です。左右別に保存し、初期値は各 0 cm です。旧設定の共通値は両手に引き継ぎます。Adjust の ON / OFF は左右共通です。手元ではスティックを一度中央に戻してから回し、トリガーで戻ります。VMC 画面ではドラッグで調整後、ダイヤルを左クリックするか Back を押して確定します。調整値は自動保存されます。

**Hand Adjust → Debug** を ON にすると、位置・回転補正前のコントローラ原点に直径 5 cm の球を表示します。左は水色、右はマゼンタです。Adjust の状態とは独立し、起動時は OFF です。

**Hand Adjust → Left Hand / Right Hand → Rotation → X / Y / Z** では、コントローラのローカル軸を基準に手の向きを −180°〜＋180° 調整できます。中央は 0° です。指の付け根の目標位置は変えず、手首と指を一緒に回します。

Adjust の ON / OFF と左右の位置・回転の XYZ 補正値は VMCReplaceAvatar.json に自動保存され、次回起動時に復元されます。Debug は保存されません。

Hand Adjust を ON に設定しても、VMC のキャリブレーションが完了するまでは WAIT と表示し、腕の補正を停止します。完了後は保存した設定に従います。Hand Adjust は SteamVR の Standing 空間の位置を HMD と同じ基準で VMC の表示座標に変換します。VMCSpout の両眼カメラ使用時は HandTrackerRoot とカメラの親を経由し、SelfScale を個別に追加適用しません。

Hand Adjust は腕について Locomotion より優先されます。片手の追跡が外れたときはその側だけ、キャリブレーションや床調整の間は両側とも通常の動作に戻ります。設定は手元と VMC 画面で共通で、次回起動時にも引き継ぎます。

**Setting → Locomotion** はア　バターを読み込むたびに OFF で始まります。ON にするとアバターの Locomotion コントローラーが首・頭、両腕、両手の指、両脚を動かします。腰の水平移動から VelocityX・VelocityZ・VelocityMagnitude を計算し、停止中や歩行中のアニメーションはコントローラーの設定に従います。OFF で これらのボーンは VMC の追跡に戻ります。ImitatedDescriptor の External と Overlay に対応し、FX とは別の Locomotion コントローラーが必要です。VMC 向けの External 出力では ON の間だけ Overlay に切り替えます。利用できない場合は N/A と表示します。

画面下部の Protocol の左にある Expression ボタンで開きます。円形メニューの項目をクリックすると、手元のメニューと同じアバターを操作できます。Radial Puppet は選択したボタンの円周をドラッグし、ダイヤルの左クリックまたは Back で確定します。Two Axis・Four Axis Puppet は中央のパッドをドラッグします。調整が終わったら Back を押してください。

Menu settings の Menu button で、起動ボタンを Y/B（左 Y・右 B、初期設定）と X/A（左 X・右 A）から選べます。Confirm で手元の円形メニュー全体の決定方法を切り替えます。起動ボタン、決定方法、Menu Size（サイズ）、Hold time（長押し時間）は VMCReplaceAvatar.json に自動保存され、次回起動時に復元されます。

- **Trigger** は方向を選んでトリガーを押すと決定します。
- **Full tilt（初期設定）** はスティックを95%以上倒すと決定します。次の操作は一度中央付近（25%以下）に戻してから行います。Puppet の値を調整中は自動決定しません。

変更はすぐに反映され、次回起動時も維持されます。Restore menu defaults で起動ボタン、決定方法、手元のメニューサイズ、長押し時間を初期値に戻します。

### コントローラの円形メニュー

1. **Expression** でアバターの ImitatedDescriptor に含まれるメニューを開きます。
2. **Calibration** で I Pose または T Pose を選んで決定します。正面に全身ミラーが表示されるので、3秒の待機中にポーズを取ってください。キャリブレーションが終了するとミラーは自動で閉じます。VRM の読み込みが必要です。
3. **Load Avatar** で履歴からファイル名を選んで決定すると読み込みます。存在する .avatar を最近使った順に6件ずつ表示します。Next で次のページへ、Back で前のページへ戻ります。
4. **Setting** の Menu Size でスティックを一度中央に戻してから回すと、手元のメニューサイズを50～200%に調整できます。トリガーか起動ボタンの短押しで調整を終えます。Confirm は選択するたびに Full tilt と Trigger が切り替わり、現在の設定が表示されます。画面の Expression パネルと設定を共有します。

  
## 設定
<img width="1283" height="749" alt="image" src="https://github.com/user-attachments/assets/3bef98f3-14ff-4827-a041-16c3c53c91ae" />

### AvatarChange  
[Physics Converter](https://github.com/Snow1226/PhysicsConverter)で出力したアバターを読み込みます。  
VMCに通常のVRMがロード済みの場合は、そのVRMを引き続き使用します。未ロードの場合やメモリ内のモデルから別の .avatar に切り替える場合は、選択した .avatar からVRM 1.0を毎回生成します。生成したVRMのファイルや一時ファイルは作成しません。以前の GeneratedVRM フォルダのファイルは削除しません。

#### BlendShapeProxy の関連付け

1. .avatar を読み込み、**BlendShape sync → BlendShapeProxy Setup** を開きます。
2. **Save JSON** で保存するか、既存のJSONを **Load JSON** で選択します。.avatar とJSONのフルパスの対応が VMCReplaceAvatar.json の `blendShapeJsonByAvatar` に保存されます。
3. **Apply** で現在の編集内容をすぐに反映します。Apply だけではJSONを更新しません。
4. 次回同じ .avatar を読み込むと、関連付けたJSONを読み直し、メモリ内で生成するVRM 1.0の表情に反映します。別フォルダの同名アバターには別々の設定を使用できます。

JSONが見つからない場合や、表情名・メッシュ名・シェイプ名が一致しない場合は、ログに警告を出して自動割り当てを使用します。ファイルを移動した場合は再度 **Load JSON** で関連付けてください。

### Avatar Self Scaling  
VirtualMotionCaptureはキャリブレーション後に身長に合わせるために、  
カメラの位置が実際の位置よりアバターに近づきます。  
そのためBeatSaberでカメラに寄るとカメラ位置より手前でアバターが消失するため、
チェックを入れるとカメラ位置を本来の位置（SpoutCameraのみ）に戻し、アバターそのもののサイズを調整します。
  
### Display Dummy Floor  
VirtualMotionCapture内に床を表示します。SpoutCameraには映りません。
  
### Height Adjust Offset  
アバターロード時に靴やヒールを探して床面を自動で調整しますが、
調整が必要な場合に手動で調整してください。
こちらもキャリブレーション前に調整してください。

### Select footwear  
床面調整のため、靴やヒール等のメッシュを選択し、Adjustボタンを押すことで床面に合わせます。  
ロード時に自動で実行しますが、衣装によっては靴より下になるメッシュがある場合があるため、  
その場合には手動で靴を選択し、Adjustを押してください。  
  
### Blendshape Sync Mesh  
チェックを入れたVRMアバターにあるMeshのシェイプキーを、ロードしたVRCアバターで同期します。
基本的には顔メッシュ（Body）にチェックをいれて使用します。

**Use Face Sync** は初期状態で ON です。
ON ：VMC側で制御されます。フェイストラッキングやVMC側のショートカットによる表情制御はこちらを使用します。  
OFF：Animator側で制御されます。VRC同様のハンドサインやExpressionMenu側から表情を変える場合はこちらを使用します。  

"Ignore Sync if initial value"にチェックを入れると読み込んだアバターのBlendShapeが0でないものは同期しなくなります。  
（顔や目の形変更等のBlendshape想定）  
VRM出力時に不要なシェイプを削除している場合は不要なはずです。  

### BlendShapeProxy Setup
<img width="1276" height="748" alt="image" src="https://github.com/user-attachments/assets/b1c56b38-96f0-4d0f-a3e5-30e5e62f1f47" />
VRM BlendShapeProxyと顔のBlendShapeの割り当てが可能です。
SaveVRMで生成したVRMに保存されます。
Load、Save JSONで別ファイルに保存できます。アバターの反映にはSaveVRMが必要です。
  
### Display UI at Startup  
VirtualMotionCapture起動時にこのUIを表示するかどうかを選択します。  
非表示にした後は”TABキー”か”詳細設定のロード済みModリスト”から再度表示させることができます。  

## Light  
### Use VRCLV
オンにすると、左右のセイバーライトと Directional Light に VRCLightVolumes を使用します。初期値はオフです。
対応シェーダーと配布物の VirtualMotionCapture_Data/Managed/red.sim.LightVolumes*.dll が必要です。
セイバーは Range の代わりに Source size で光源サイズを調整します。
Directional Light は /VMC/Ext/DirectionalLight の受信時に VRCLV に切り替わり、OSC の回転と色を使って遠方の点光源で平行光を近似します。
初回受信前と、最後の受信から10秒経過した後は VMC 標準の Directional Light に戻ります。
Intensity multiplier で VRCLV 使用時の強さを VMC 標準の 0～20 倍に調整できます。初期値は 2.5 倍です。

### Use SaberLight
BeatSaberからVMCLightModで送信されたセイバーライトを使用するかのチェックです。

### SaberLight Range
セイバーライトの影響距離です。

### SaberLight Intensity
セイバーライトの強さです。  
  
## VMC Protocol
### Floor Offset Sender  
BeatSaberに床面調整用の命令を送信するポートを指定します。  
通常変更する必要はありません。  
    
### Light Receiver Port
BeatSaberのVMCLight Modから受信するポートを指定します。  
通常変更する必要はありません。  
