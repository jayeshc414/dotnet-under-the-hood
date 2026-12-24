#!/bin/bash
# Pods that restart in a loop, on a real cluster. Needs kind, kubectl and docker; build the image first:
#   dotnet publish -c Release -o bin/publish && docker build -t uth-shop:1 .
set -e
export KUBECONFIG=${KUBECONFIG:-$(mktemp)}
C=${CLUSTER:-uth-probes}; start=0
say() { echo "[$(( $(date +%s) - start )) s] $*"; }
pods() { kubectl get pods -l app=$1 --no-headers 2>/dev/null | awk '{printf "    %-28s ready %s  %-18s restarts %s\n", $1, $2, $3, $4}'; }

deploy() { # name replicas warmup env-db probes
cat <<YAML | kubectl apply -f - >/dev/null
apiVersion: apps/v1
kind: Deployment
metadata: { name: $1 }
spec:
  replicas: $2
  selector: { matchLabels: { app: $1 } }
  template:
    metadata: { labels: { app: $1 } }
    spec:
      terminationGracePeriodSeconds: 15
      containers:
      - name: $1
        image: uth-shop:1
        ports: [ { containerPort: 8080 } ]
        env: [ { name: WARMUP_SECONDS, value: "$3" }, { name: DB, value: "$4" } ]
$5
---
apiVersion: v1
kind: Service
metadata: { name: $1 }
spec: { selector: { app: $1 }, ports: [ { port: 80, targetPort: 8080 } ] }
YAML
}
LIVE='        livenessProbe: { httpGet: { path: /health/live, port: 8080 }, periodSeconds: 5, failureThreshold: 3 }'
LIVE_DB='        livenessProbe: { httpGet: { path: /health, port: 8080 }, periodSeconds: 5, failureThreshold: 3 }'
READY_DB='        readinessProbe: { httpGet: { path: /health, port: 8080 }, periodSeconds: 5, failureThreshold: 3 }'
READY='        readinessProbe: { httpGet: { path: /health/live, port: 8080 }, periodSeconds: 5 }'
PAUSE='        lifecycle: { preStop: { sleep: { seconds: 5 } } }'
STARTUP='        startupProbe: { httpGet: { path: /health/live, port: 8080 }, periodSeconds: 5, failureThreshold: 24 }'

trap 'echo "failed at line $LINENO" >&2' ERR
if ! kind get clusters 2>/dev/null | grep -qx "$C"; then
  # both settings are only for hosts like CI containers and sandboxes: the kubelet refuses cgroup v1 unless told otherwise,
  # and system pods ask for an out-of-memory score that a restricted host doesn't let them set
  kind create cluster --name "$C" ${NODE_IMAGE:+--image $NODE_IMAGE} --kubeconfig "$KUBECONFIG" --wait 90s --config - <<YAML
kind: Cluster
apiVersion: kind.x-k8s.io/v1alpha4
kubeadmConfigPatches:
- |
  kind: KubeletConfiguration
  failCgroupV1: false
containerdConfigPatches:
- |-
  [plugins.'io.containerd.cri.v1.runtime']
    restrict_oom_score_adj = true
YAML
fi
kind get kubeconfig --name "$C" > "$KUBECONFIG"; kind load docker-image uth-shop:1 --name "$C"
kubectl delete deploy,svc,pod --all --now --wait=true >/dev/null 2>&1 || true

ALL="$STARTUP
$READY
$LIVE"
# --- version 1 starts in 2 s. "shop" has a liveness probe only, "shop-probes" all three, "shop-pause" also waits 5 s before a pod stops;
# two more services check the database
deploy shop 3 2 "" "$LIVE"; deploy shop-probes 3 2 "" "$ALL"; deploy shop-pause 3 2 "" "$ALL
$PAUSE"; deploy live-db 3 2 "http://db/health/live" "$LIVE_DB"; deploy ready-db 3 2 "http://db/health/live" "$LIVE
$READY_DB"
kubectl create deployment db --image=uth-shop:1 --dry-run=client -o yaml | kubectl apply -f - >/dev/null; kubectl set env deploy/db ROLE=db >/dev/null; kubectl expose deployment db --port 80 --target-port 8080 >/dev/null
for t in shop shop-probes shop-pause live-db ready-db; do kubectl run load-$t --image=uth-shop:1 --env=ROLE=load --env=TARGET=http://$t/ >/dev/null; done
for d in shop shop-probes shop-pause live-db ready-db db; do kubectl rollout status deploy/$d --timeout=60s >/dev/null; done; sleep 8
start=$(date +%s); echo "start $start"; sleep 5

say "deploy version 2 of shop, shop-probes and shop-pause: it now loads price lists for 25 s before it listens"
deploy shop 3 25 "" "$LIVE"; deploy shop-probes 3 25 "" "$ALL"; deploy shop-pause 3 25 "" "$ALL
$PAUSE"
( sleep 5; say "the database goes away"; kubectl scale deploy/db --replicas=0 >/dev/null; sleep 35; say "the database is back"; kubectl scale deploy/db --replicas=1 >/dev/null ) &
for t in 12 12 20 20 26; do sleep $t; say "kubectl get pods"; pods shop; done
pod=$(kubectl get pods -l app=shop -o name | head -1); say "what one pod logged before its last restart"; kubectl logs --previous "$pod" | sed 's/^/    /'
say "events of one pod"; kubectl events --for pod/$(kubectl get pods -l app=shop -o name | head -1 | cut -d/ -f2) 2>/dev/null | awk '{$1="";$2=($2=="Normal"||$2=="Warning")?$2:$2; print "   " $0}' | tail -8
say "the services whose health check asks the database"; pods live-db; pods ready-db
say "kubectl get pods, for the deployments with a startup and a readiness probe"; pods shop-probes; pods shop-pause
say "kubectl rollout undo deploy/shop"; kubectl rollout undo deploy/shop >/dev/null; sleep 20; say "kubectl get pods"; pods shop; pods shop-probes; pods shop-pause
for t in shop shop-probes shop-pause live-db ready-db; do echo "--- requests to $t: seconds since start, ok, failed (20 a second)"; kubectl logs load-$t | awk -v s=$start '$1>=s {print $1-s, $3, $5}'; done
kubectl delete deploy,svc,pod --all --now --wait=false >/dev/null
