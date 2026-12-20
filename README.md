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
