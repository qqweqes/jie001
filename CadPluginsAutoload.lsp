;;; WmsEquipmentPluginAutoload.lsp（可与 dll 同目录重命名沿用）
;;; 浩辰 CAD 启动时自动加载 WmsEquipmentPlugin.dll（WMS 前缀命令，与插件1 的 CadPlugins.dll / LC* 区分）。
;;;
;;; 使用步骤：
;;; 1. 将本文件复制到与 WmsEquipmentPlugin.dll 同一目录（或任意固定位置）。
;;; 2. 用记事本打开本文件，将下方路径改为您实际放置 WmsEquipmentPlugin.dll 的完整路径。
;;;    路径可使用正斜杠 /，例如：D:/WmsPlugins/LogisticsStat/WmsEquipmentPlugin.dll
;;; 3. 在浩辰 CAD 中输入 APPLOAD，在对话框中点击“启动组”下的“内容”；
;;;    添加本 .lsp 文件到启动组，确定后关闭。
;;; 4. 重启浩辰 CAD，插件将自动加载，可在“加载应用程序”的启动组中看到本项。

(defun S::STARTUP ()
  (command "_.NETLOAD" "D:/WmsPlugins/LogisticsStat/WmsEquipmentPlugin.dll")
)
