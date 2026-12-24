# VMC Replace Avatar
VRCアバターから揺れものをImitatedPhysicsに変換し出力したアバターデータを読み込み、  
VRMと置き換えるVMCMod  
BeatSaber用アバターとして使用することを想定しています。  
  
## 必要なもの
・VirtualMotion Capture (ModはFANBOX支援版限定の機能です）  
[https://vmc.info/](https://vmc.info/)  

・基準となるVRM  
VirtualMotionCaptureが制御するVRMからアバターの動きをもらうため、  
基本となるVRMが１つ必要になります。  
読み込むVRCアバターと同じ素体のVRMが必要です。  
  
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

**Setting → Locomotion** はアバターを読み込むたびに OFF で始まります。ON にするとアバターの Locomotion コントローラーが首・頭、両腕、両手の指、両脚を動かします。腰の水平移動から VelocityX・VelocityZ・VelocityMagnitude を計算し、停止中や歩行中のアニメーションはコントローラーの設定に従います。OFF で これらのボーンは VMC の追跡に戻ります。ImitatedDescriptor の External と Overlay に対応し、FX とは別の Locomotion コントローラーが必要です。VMC 向けの External 出力では ON の間だけ Overlay に切り替えます。利用できない場合は N/A と表示します。

画面下部の Protocol の左にある Expression ボタンで開きます。円形メニューの項目をクリックすると、手元のメニューと同じアバターを操作できます。Radial Puppet は選択したボタンの円周をドラッグし、Two Axis・Four Axis Puppet は中央のパッドをドラッグします。調整が終わったら Back を押してください。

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
VRMのロードをしていなくてもロードできるようになりました。
内部的にVRM1を生成しています。BlendShapeはある程度は自動割り当てしますが、BlendsShapeProxt Setupから手動設定と保存、読み込みができます。
BlendShape設定済みのVRMを先にVMC側でロードしておく今までの動作も可能です。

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
