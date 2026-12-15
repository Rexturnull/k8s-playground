k8s-playground
===
A Kubernetes playground: using a simple .NET website as an example, build a local cluster with Minikube and go from plain YAML deployments, to Helm packaging, all the way to GitOps.

# Demo Website
The website in `app/` shows which Pod served the request, the values it reads from ConfigMap / Secret, and the Git commit deployed by Argo CD. The Connection Test panel makes the Pod call other Services from inside the cluster, to try out Service DNS and load balancing.

<img src="./docs/_src/Pod-Connection-Web.png" width="720" alt="Demo website showing Pod info, Git history and Connection Test" />

# Blog

This project is meant to be studied alongside the following blog posts. The posts explain the concepts, while this repo provides hands-on example files:

1. [Kubernetes Architecture and Deployment in Practice](https://rexturnull.github.io/posts/containerization/kubernetes/k8s/): Pod, Deployment, Service, Ingress, ConfigMap, Secret and Namespace, deploying `k8s-practice/k8s/` with Minikube
2. [Helm: The Package Manager for Kubernetes](https://rexturnull.github.io/posts/containerization/kubernetes/helm): package YAML into a Chart, generate per-environment configs with values and manage release versions, see `k8s-practice/helm-chart/`
3. GitOps (work in progress): use this repo as the Argo CD deployment source and auto-sync to the cluster on push, see `k8s-practice/argocd/`

# Project Structure

```
k8s-playground
└── k8s-practice/
    ├── app/               # .NET demo website and Dockerfile
    ├── k8s/               # Plain K8s YAML (identical resources in ns1 and ns2)
    ├── helm-chart/        # Helm Chart packaged from k8s/
    └── argocd/            # Argo CD Application definitions (GitOps)
```
