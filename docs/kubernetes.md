Kubernetes
===
🔙 [MENU README](../../../README.md)


Kubernetes 一詞源自希臘文，意為「舵手」，象徵引導一個個貨櫃容器（Container）駛向它們該去的地方。由於名稱較長，取首字母 K 與尾字母 s，中間 8 個字母以數字 8 代替，因此常簡稱為 K8s。

# Why Kubernetes
傳統上，系統需要多少個節點，就準備多少臺實體主機，並將對應的應用程式部署上去。然而，這種做法容易造成資源分配不均與浪費，某些應用程式可能只需要少量運算資源，卻獨佔了整臺機器。同時，一旦機器故障，或使用量超過系統負荷，都得仰賴人工介入檢查與維護。若只是少量機器，這些瑣事還能勉強應付；但當規模持續擴大，需要同時部署、管理成千上萬臺機器與應用程式時，情況就會變得混亂且難以掌控。

<img src="./_src/Resource-Allocation.drawio.svg" width="600" alt="Uneven resource allocation across physical machines" />


# Google Borg
Google 早年便在公司內部發展出一套名為 Borg 的部署管理系統，將應用程式的部署與管理問題予以虛擬化、自動化，同時兼顧系統資源的分配管理，以最低的成本將資料中心的資源利用率極大化。
2014 年，Google 將這套系統以 Kubernetes 之名開源釋出，徹底顛覆了整個網路服務產業。根據 CNCF 2023 年度調查，全球有 84% 的企業正在使用或評估使用 Kubernetes。


# K8s Architecture

## Cluster, Node, Pod & Deployment

> 在 Cluster 中部署應用程式，需先將它包裝成 Container，再把一到多個 Container 包裝成 K8s 最小執行單位 Pod，最後由 Control Plane 把 Pod 排程到合適的 Node 上執行。

<table style="border:none;border-collapse:collapse;">
<tr>
<td style="border:none;padding:0;"><img src="./_src/Cluster-Physical.drawio.svg" width="400" alt="Kubernetes cluster physical view" /></td>
<td style="border:none;padding:0;"><img src="./_src/Cluster-Virtual.drawio.svg" width="400" alt="Kubernetes cluster virtual view" /></td>
</tr>
</table>


- **Cluster**：由多臺機器組成的叢集，對外是提供運算資源的單位；實體上是一群機器，抽象上則像一座有自己內網的虛擬資料中心
- **Node**：Cluster 中的一臺機器，分為負責排程與管理資源的 **Control Plane**，以及接收指令、實際執行 Pod 的 **Worker Node**
- **Pod**：K8s 的最小執行單位，抽象概念上可視為一臺虛擬主機，Pod 的資訊記錄在 Control Plane，實際運行在 Node 上
- **Deployment**：可單獨部署一個 Pod，也可透過 Deployment 批量部署多個相同的 Pod，達到水平擴充與自我修復的效果


## Service

> Pod 能順利執行起來後，下一個要解決的問題，就是打通 Pod 與 Pod 之間的網路連線。

<table style="border:none;border-collapse:collapse;">
<tr>
<td style="border:none;padding:0;"><img src="./_src/Service-Physical.drawio.svg" width="400" alt="Kubernetes service physical view" /></td>
<td style="border:none;padding:0;"><img src="./_src/Service-Virtual.drawio.svg" width="400" alt="Kubernetes service virtual view" /></td>
</tr>
</table>

Cluster 有自己的內網並與外界隔絕。Pod 建立時會被隨機分配一個內網動態 IP，但 Pod 隨時可能被重建、IP 也會跟著改變。因此需要一個**內部的虛擬路由器**作為 Pod 的網路接口，把流量導向對應的 Pod，這個元件就是 **Service**。

## Ingress

> Pod 之間能互相溝通後，接著要打通 Cluster 內部與外部的網路連線。

<table style="border:none;border-collapse:collapse;">
<tr>
<td style="border:none;padding:0;"><img src="./_src/Ingress-Physical.drawio.svg" width="400" alt="Kubernetes ingress physical view" /></td>
<td style="border:none;padding:0;"><img src="./_src/Ingress-Virtual.drawio.svg" width="400" alt="Kubernetes ingress virtual view" /></td>
</tr>
</table>

我們需要一個對外的虛擬路由器來對接外部流量，這個元件就是 **Ingress Controller**，實體上以 Pod 的形式運行在 Node 上。

透過定義Ingress路由規則，就能串接外部請求到Service最終進入到Pod中進行處理，並將結果沿相反路徑回覆給請求者

## ConfigMap, Secret & Namespace

> 我們常把應用程式的參數抽離成環境變數，這樣要修改參數時，不需要大費周章重新打包、部署

<table style="border:none;border-collapse:collapse;">
<tr>
<td style="border:none;padding:0;"><img src="./_src/Config-Physical.drawio.svg" width="400" alt="Kubernetes configmap secret namespace physical view" /></td>
<td style="border:none;padding:0;"><img src="./_src/Config-Virtual.drawio.svg" width="626" alt="Kubernetes configmap secret namespace virtual view" /></td>
</tr>
</table>

- **ConfigMap**：存放一般的設定參數（明碼）
- **Secret**：存放密碼等機敏資訊
- **Namespace：** K8s 為了讓專案之間能在邏輯上彼此隔離，提供 Namespace，對不同專案做明確的切割與管理。 Pod 和 Service 都必定隸屬於某個 Namespace，K8s 也會為每個 Pod 和 Service 建立各自的 DNS record，讓 Cluster 內部的應用程式能透過簡單的 DNS 規則互相溝通。


![](./minikube.md)


![](./helm.md)


# Headlamp

> 前面都是透過 kubectl 指令查看資源，但元件一多，就很難一眼看出彼此之間的關係。

Headlamp 是 CNCF 的 K8s 圖形化管理工具，會直接讀取 `~/.kube/config` 連線到 Cluster，不需要額外在 Cluster 裡安裝任何元件
```bash
# Install
brew install --cask headlamp

# Make sure the cluster is running and the context is minikube
minikube status
kubectl config current-context

open -a Headlamp
```

開啟後選擇 `minikube`，左側點選 **Map**，上方 Namespace 篩選 `ns1`、`ns2`，就能看到各元件之間的拓撲圖

<img src="./_src/Headlamp-Map.png" width="800" alt="Headlamp Map view of ns1 and ns2 components" />

> 圖中可以看到 Ingress → Service → Pod 的流量路徑；而 Deployment 其實是透過 **ReplicaSet** 來維持 Pod 的數量，再由 ReplicaSet 管理底下的多個 Pod。


# K8s Distributions
除了自行建置的原生 K8s，雲端廠商與廠商也推出各自的代管或發行版本，底層仍是 Kubernetes，差異在於管理介面、整合服務與維運方式：

- [AKS](./aks.md)：Azure 的代管 K8s 服務，由 Azure 負責 Control Plane 的維運
- OpenShift：Red Hat 以 K8s 為核心，加上 CI/CD、Route、SCC 等企業功能的發行版

# Summary
從傳統實體機器，抽象到 VM 虛擬機器，再抽象到容器化的 Docker，進而發展出大規模協作管理機器與部署容器的 Kubernetes 以及 Helm。人們不斷透過一層層的技術堆疊，試圖把複雜到不可控的東西抽象化、模組化，使其變得可控。

然而抽象並非毫無成本，除了額外的學習門檻，這些抽象化的解決方案往往是**犧牲某些彈性與效率**換來的：

- 高階語言帶來更高的開發效率與可讀性，但執行效率往往不如低階語言，因此對效能要求高的情境，通常仍會選用較低階的語言開發
- 同理，Kubernetes 讓我們省去管理機器與部署應用的煩惱，卻也失去了部分對底層資源的控制權，並需要額外資源來維持抽象層，可能帶來更高的營運成本

因此評估解決方案時仍得視情況而定：面對複雜的問題，抽象化的解法讓我們更能掌控全局；面對不複雜的問題，殺雞焉用牛刀，低階的解法往往才是有效率的好解法。






