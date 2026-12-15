Helm
===
🔙 [MENU README](../../../README.md)


Helm 英文意為「舵」，象徵它是協助舵手（Kubernetes）掌舵時不可或缺的工具，是一套專為 Kubernetes 而生的 **Package 管理系統**。

# Why Helm
透過 Pod、Deployment、Service、Ingress、ConfigMap、Secret、Namespace 等基礎元件的組合，就能在 K8s 上打造出符合自身需求的系統。但光是建立一套簡單的系統，就得牽扯許多 K8s 元件、執行一大堆 `kubectl apply`；隨著系統越來越複雜，元件數量終將變得難以維護。

因此需要一個 Package 管理系統，將一整組元件打包成 Package，以整包為單位進行部署或更新，原本一連串的 `kubectl apply`，只需一個指令就能全部搞定。

<img src="./_src/Helm-Package.png" width="600" alt="Packaging ns, cm, secret, pod, deploy, svc and ing into a Helm package" />

# Helm Chart
在 Helm 的世界裡，Package 被稱為 **Helm Chart**，意為航海圖

- 事先把航海路線（系統所需的元件與設定）定義好，舵手只要依照航海圖執行，就能抵達預想的目的地
- 一整組定義好的系統能以 Package 的形式被**分享**與**重複使用**

# Helm Practice
```bash
brew install helm

cd k8s-practice
helm create helm-chart
```

## Chart Arch

```
helm-chart/
├── Chart.yaml      # Chart 的主要資訊
├── values.yaml     # 抽離出來的變數
├── charts/         # 相依的其他 Chart
└── templates/      # 要打包的 K8s 元件 yaml
```

## Package Helm Chart
1. 清空 `templates/` 目錄
2. 將 `ns1` 底下的元件放入 `templates/`，並拿掉檔名中的 id 數字（如 `deploy1.yaml` → `deploy.yaml`）；Namespace 本身不放入，改由 `helm install` 建立
3. 將元件中的 id 數字及 Deployment 的 `replicas` 抽離成變數，統一定義在 `values.yaml`

`values.yaml`
```yaml
nsId: 1
replicas: 3
```

`templates/deploy.yaml`
```yaml
apiVersion: apps/v1
kind: Deployment
metadata:
  name: deploy{{ .Values.nsId }}
  namespace: ns{{ .Values.nsId }}
spec:
  replicas: {{ .Values.replicas }}
  ...
```

如此一來，就已經把整套系統打包成 Helm Chart 了。

若在某些情況下需要**複寫部分變數**，可將要複寫的變數和值做成獨立檔案。例如為 `ns2` 準備 `values-ns2.yaml`，將 `nsId` 複寫為 2：

`values-ns2.yaml`
```yaml
nsId: 2
```


```bash
cd k8s-practice/helm-chart

# 在 chart 目錄下，將 templates 套入 values 後渲染出最終 yaml
helm template .
# 以 values-ns2.yaml 複寫預設的 values.yaml
helm template . --values=values-ns2.yaml
# 直接在指令列複寫單一變數，效果同上
helm template . --set nsId=2
```

## Deploy
```bash
# 清掉先前用 kubectl apply 建立的元件，Helm 無法接管非它建立的資源
kubectl delete namespace ns1
kubectl delete namespace ns2
```
```bash
# 以 release 名稱 chart1 部署到 ns1
# --create-namespace 會在 ns 不存在時自動建立
helm install chart1 . -n ns1 --create-namespace
kubectl get all -n ns1
```
```bash
# 同一個 chart 以 values-ns2.yaml 覆寫 nsId，部署成另一個 release
helm install chart2 . -n ns2 --create-namespace --values=values-ns2.yaml
kubectl get all -n ns2
```
```bash
# 開通 Ingress 對外連線，需另開終端機保持執行
minikube tunnel
```

# Helm Version Control
除了打包與安裝，Helm 也提供**版本控制**機制：每次 install、upgrade、rollback 都會產生一個新的 Revision，可隨時查看歷史紀錄並還原到任一版本。

## Upgrade
將 `values.yaml` 中的 `replicas` 從 3 改為 1：

```yaml
nsId: 1
replicas: 1
```
```bash
# 以修改後的 chart 更新 chart1，產生 Revision 2
helm upgrade chart1 . -n ns1
# deploy1 的 Pod 數量變為 1 個
kubectl get pods -n ns1

# 查看 chart1 的歷史更動紀錄
helm history chart1 -n ns1
```
<img src="./_src/Helm-Upgrade.png" width="700" alt="helm upgrade sets deploy1 replicas to 1, history shows revision 2" />

> `helm upgrade` 只會套用 chart 的差異；若只改了 `app/` 程式碼、chart 沒變，Pod 不會被重建，需依 [Minikube Redeploy](./minikube.md#redeploy) 的步驟重新 build image 並 `kubectl rollout restart`。

## Rollback
```bash
# 不指定版本則還原到上一版（Revision 1），產生 Revision 3
helm rollback chart1 -n ns1
# deploy1 的 Pod 數量變回 3 個
kubectl get pods -n ns1
helm history chart1 -n ns1
```
<img src="./_src/Helm-Rollback.png" width="700" alt="helm rollback to previous revision restores 3 pods, history shows revision 3" />

```bash
# 指定還原到 Revision 2（replicas 為 1），產生 Revision 4
helm rollback chart1 2 -n ns1
# deploy1 的 Pod 數量再次變為 1 個
kubectl get pods -n ns1
helm history chart1 -n ns1
```
<img src="./_src/Helm-Rollback-Revision.png" width="700" alt="helm rollback to revision 2 sets 1 pod, history shows revision 4" />

Rollback 不會刪除歷史，而是以目標版本的內容產生一個新的 Revision，因此 `helm history` 會保留每一次的還原紀錄

# Cleanup
最後移除先前安裝的 Helm Chart，並刪除 Minikube 建立的 Cluster，結束這次 Demo。

```bash
# 移除 release 及其建立的所有元件（helm delete 為 helm uninstall 的別名）
helm delete chart1 -n ns1
helm delete chart2 -n ns2
helm list -A

# 由 --create-namespace 建立的 namespace 不會隨 release 移除
kubectl delete namespace ns1 ns2
```
```bash
# 先在 tunnel 的終端機按 Ctrl+C 停止，再刪除整個 Cluster
minikube delete
```

# Artifact Hub
除了自行打包 Helm Chart，公開的 [Artifact Hub](https://artifacthub.io/) 上也有許多社群無私分享的實用 Helm Chart（如 ingress-nginx、Prometheus、Grafana 等），可直接套用。

```bash
# 以 Artifact Hub 上的 Bitnami nginx 為例
helm repo add bitnami https://charts.bitnami.com/bitnami
helm search repo nginx
helm install my-nginx bitnami/nginx
```