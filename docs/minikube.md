Minikube
===
🔙 [MENU README](../../../README.md)


> Minikube quickly sets up a local Kubernetes cluster on macOS, Linux, and Windows. We proudly focus on helping application developers and new Kubernetes users.
> https://minikube.sigs.k8s.io/docs/



# Install
本文章使用 Podman 當容器引擎，不是 Docker Desktop，驅動要指定 `podman`
```bash
# Install
brew install minikube

# start podman machine first, then minikube with the podman driver
podman machine start
minikube start --driver=podman
```
kubectl 是操作 Cluster 的指令工具，透過 brew 安裝 Minikube 時會一併裝好。

啟動後先觀察看看 Cluster 裡預設有哪些資源
```bash
kubectl get nodes
kubectl get namespaces
kubectl get pods
kubectl get pods -A 
kubectl get services -A 
```

<img src="./_src/Minikube-Initial-Output.png" width="600" alt="kubectl output right after minikube start" />

<img src="./_src/Minikube-Initial.drawio.svg" width="1000" alt="Minikube cluster right after start" />


**Node**：
只有一臺 `minikube`，同時身兼 Control Plane 與 Worker Node；`ROLES` 雖然只顯示 `control-plane`，但一樣能執行 Pod

**Namespace**：
預設建立 4 個 Namespace，應用程式沒指定時會放在 `default`，K8s 的系統元件則集中在 `kube-system`

**Pod**：
`default` 底下還沒有任何 Pod；加上 `-A` 查看所有 Namespace，會發現 Control Plane 的元件其實也是以 Pod 的形式運行在 `kube-system` 中
- `kube-apiserver`：Cluster 的唯一入口，kubectl 的指令都是送到這裡
- `etcd`：儲存 Cluster 所有狀態的資料庫
- `kube-scheduler`：決定 Pod 要排程到哪個 Node
- `kube-controller-manager`：持續讓實際狀態符合期望狀態，例如 Pod 掛了就補上
- `coredns`：提供 Cluster 內部的 DNS 解析
- `kube-proxy`：在 Node 上維護 Service 的網路轉發規則
- `kindnet`：負責 Pod 之間的網路連線
- `storage-provisioner`：Minikube 提供的儲存空間配置元件

**Service**：
`default` 中的 `kubernetes` 是 API Server 在 Cluster 內部的入口；`kube-system` 中的 `kube-dns` 則對應 CoreDNS，讓 Pod 能透過名稱找到 Service

# k8s practice

練習專案放在 [k8s-practice/](../k8s-practice)：
`app/` 是 .NET 網站，`k8s/` 是對應的 K8s 元件 YAML 檔案。我們建立兩個 Namespace，裡面的資源完全相同，包含 Pod 與 Deployment，結構如下：

```text
minikube
├── ns1
│   ├── cm1、secret1
│   ├── po1 → po1-svc
│   ├── deploy1 → deploy1-svc
│   └── ing1
└── ns2
    ├── cm2、secret2
    ├── po2 → po2-svc
    ├── deploy2 → deploy2-svc
    └── ing2
```

<img src="./_src/Minikube-Practice.drawio.svg" width="560" alt="Practice resources in two namespaces" />


## Container Build
```bash
podman build -t k8s-demo-app:latest ./k8s-practice/app

podman images

podman run --rm -p 8080:8080 \
  -e MESSAGE="local test" \
  -e USERNAME="rex" \
  -e PASSWORD="local-test-password" \
  k8s-demo-app:latest

curl http://localhost:8080/
```
```bash
# confirm after stop: --rm means the container is auto-removed once stopped
podman ps
podman ps -a
podman stop <container-name-or-id>
podman image prune
```

## Step-by-Step Deploy
ns1 先一步步部署，每建一種資源就觀察結果
```bash
# 1. Build Image
minikube image build -t k8s-demo-app:latest ./k8s-practice/app

# 2. Namespace
kubectl apply -f k8s-practice/k8s/ns1.yaml
kubectl get namespaces

# 3. ConfigMap & Secret (read by the Pod at startup, must exist first)
kubectl apply -f k8s-practice/k8s/cm1.yaml
kubectl apply -f k8s-practice/k8s/secret1.yaml
kubectl get configmap,secret -n ns1

# 4. Pod
kubectl apply -f k8s-practice/k8s/po1.yaml
kubectl get pods -n ns1
kubectl port-forward -n ns1 pod/po1 8080:8080
# open another terminal and curl localhost:8080
```
```bash
# 5. Service for the Pod
kubectl apply -f k8s-practice/k8s/po1-svc.yaml
kubectl get svc -n ns1

# 6. Deployment: you'll see 3 deploy1-xxxxx Pods
kubectl apply -f k8s-practice/k8s/deploy1.yaml
kubectl get pods -n ns1

# self-healing: delete any deploy1 Pod and the Deployment immediately replaces it
kubectl delete pod -n ns1 <deploy1-xxxxx>
kubectl get pods -n ns1

# 7. Service for the Deployment
kubectl apply -f k8s-practice/k8s/deploy1-svc.yaml
```

## Deploy All at Once
ns2 直接整個資料夾一次部署，已存在的 ns1 資源不會被重建。

```bash
# Namespace must exist first, otherwise cm2.yaml 
# (sorted before ns2.yaml) can't find ns2
kubectl apply -f k8s-practice/k8s/ns2.yaml
kubectl apply -f k8s-practice/k8s/

kubectl get all -n ns1
kubectl get all -n ns2
```
```bash
# ClusterIP is internal only: port-forward for testing, Ingress in practice.
kubectl port-forward -n ns2 svc/deploy2-svc 8080:80
```


## Ingress
Minikube 以 addon 的方式提供 Ingress Controller，啟用後會在 ingress-nginx 中建立對應的 Pod
```bash
minikube addons enable ingress

kubectl get pods -n ingress-nginx
```
Ingress 路由規則在 Deploy 時已一併套用，確認是否已分配到 ADDRESS
```bash
# Ingress Rule
kubectl apply -f k8s-practice/k8s/ing1.yaml
kubectl get ingress -n ns1

kubectl apply -f k8s-practice/k8s/ing2.yaml
kubectl get ingress -n ns2
```
Cluster 跑在 Podman 裡，外部連不進去，需要透過 minikube tunnel 把流量導進 Ingress Controller
```bash
# podman driver: cluster IP isn't reachable from macOS; tunnel exposes Ingress on 127.0.0.1 (keeps running, may ask for sudo)
minikube ssh -- "sudo iptables -P FORWARD ACCEPT"
minikube tunnel
```


## External Access
另開一個 Terminal，透過 Ingress 連到單獨部署的 Pod
```bash
curl http://localhost/po1
curl http://localhost/po2
```

<img src="./_src/Ingress-Curl-Pod.png" width="500" alt="curl po1 and po2 through Ingress" />

> `Server` 是處理這次請求的 Pod IP，`Username` 來自 ConfigMap，`Password` 則來自 Secret，兩個 Namespace 各自讀到自己的設定。

接著連到 Deployment，並連續發送多次請求
```bash
curl http://localhost/deploy1
curl http://localhost/deploy2

# Send 6 requests and print only the Server line
for i in 1 2 3 4 5 6; do curl -s http://localhost/deploy1 | head -1; done
```

<img src="./_src/Ingress-Curl-Deploy.png" width="640" alt="curl deploy1 and deploy2 through Ingress" />

> `deploy1` 有 3 個 Pod，從 `Server` IP 可以看到請求會落在不同的 Pod 上，代表流量被分散到 Deployment 底下的多個 Pod。

## Pod Connection
Demo 網站支援 `?url=` 參數，Pod 收到請求後會在 Cluster 內部代為連線到該網址，藉此測試 Pod 之間的連線。

同一個 Namespace 內，直接用 Service 名稱就能連到
```bash
curl "http://localhost/po1/?url=http://deploy1-svc"
```

<img src="./_src/Pod-Connection-Same-Ns.png" width="720" alt="po1 connects to deploy1-svc in the same namespace" />

跨 Namespace 則需要加上 Namespace 名稱
```bash
# <service>.<namespace>
curl "http://localhost/po1/?url=http://deploy2-svc.ns2"

# Full DNS name: <service>.<namespace>.svc.cluster.local
curl "http://localhost/po1/?url=http://deploy2-svc.ns2.svc.cluster.local"
```

<img src="./_src/Pod-Connection-Cross-Ns.png" width="720" alt="po1 connects to deploy2-svc across namespaces" />

反方向從 `ns2` 連回 `ns1` 也一樣
```bash
curl "http://localhost/po2/?url=http://deploy1-svc.ns1"
```

<img src="./_src/Pod-Connection-Reverse.png" width="720" alt="po2 connects back to deploy1-svc in ns1" />

> Namespace 只做名稱上的區隔，預設情況下不同 Namespace 的 Pod 網路是互通的，透過 K8s 的 DNS 規則就能找到彼此的 Service。

也可以用瀏覽器開啟 `http://localhost/po1`，頁面下方的 **Connection Test** 依照上面的寫法分組，直接點選就能測試連線：
- **Same Namespace**：`<service>`
- **Cross Namespace**：`<service>.<namespace>`
- **Full DNS Name**：`<service>.<namespace>.svc.cluster.local`
- **Load Balancing**：Cluster 內部經過 Service 的流量分配，連續發送 6 次請求並只列出每次的 `Server`；上面的 `for` 迴圈則是從外部經過 Ingress 的流量分配

<img src="./_src/Pod-Connection-Web.png" width="720" alt="Demo page with Ingress links and Connection Test" />

## Redeploy
修改 `app/` 的程式碼後，需要重新 build image，並讓 Pod 換上新版本：

- `podman build` 的 image 只存在本機 Podman，minikube 看不到，要用 `minikube image build` 建在 Cluster 裡
- Pod 使用 `imagePullPolicy: Never` 搭配 `latest` tag，K8s 無從得知 image 已更新，必須手動重建 Pod

```bash
# APP_VERSION is shown on the page as Image Version
# minikube uses containerd (buildctl): pass build args via --build-opt=opt=build-arg:KEY=VALUE
minikube image build -t k8s-demo-app:latest \
  --build-opt=opt=build-arg:APP_VERSION=$(git rev-parse --short HEAD) \
  ./k8s-practice/app
```
```bash
# Deployment: rolling restart replaces Pods one by one without downtime
kubectl rollout restart deploy/deploy1 -n ns1
kubectl rollout restart deploy/deploy2 -n ns2
kubectl rollout status deploy/deploy1 -n ns1

# Standalone Pod has no controller: delete and re-apply
kubectl delete pod po1 -n ns1
kubectl delete pod po2 -n ns2
kubectl apply -f k8s-practice/k8s/po1.yaml -f k8s-practice/k8s/po2.yaml
```
```bash
kubectl exec -n ns1 deploy/deploy1 -- printenv APP_VERSION
curl http://localhost/deploy1
```

> 這裡也能看出 Deployment 與單獨 Pod 的差異：Deployment 能滾動更新、服務不中斷；單獨的 Pod 只能刪掉重建。
