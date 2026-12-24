"""Compare builds of the advice-only replay over several step lengths (hours between card presses).

One run is noise: on main (87034d7) milestone 2 fell anywhere from 2,888 h to never within 8,000 h by step length alone. Compare medians and failures.

  dotnet build tools/advice-replay -c Release -o <dir>/out-A        (and out-B from another checkout: -p:RepoRoot=<path>)
  cd <dir> && python <repo>/tools/advice-replay/sweep.py A,B 22,22.5,23.5,24.5,25,25.5,26.5,27.5,28 8000

The landing tile is 4325; set the environment variable KA_TILE to land elsewhere (the replay refuses ground the lander cannot use). Check a change at other tiles too.
"""
import os,subprocess,sys,re,statistics as st
from concurrent.futures import ThreadPoolExecutor as P
sides=sys.argv[1].split(',');steps=sys.argv[2].split(',');mx=sys.argv[3] if len(sys.argv)>3 else '8000'
def go(j):
    x,s=j;o=subprocess.run([os.path.abspath(f'out-{x}/AdviceReplay.exe'),s,mx,f'{x}-{s}.cards'],capture_output=True,text=True).stdout
    open(f'{x}-{s}.txt','w').write(o);m=re.search(r'RESULT M1=(\S+) M2=(\S+) brown=(\d+) nobutton=(\d+)/(\d+)',o);return j,m
with P(9) as p: R=list(p.map(go,[(x,s) for s in steps for x in sides]))
for x in sides:
    v=[(j[1],m) for j,m in R if j[0]==x]; h=[float(m[2]) if m and m[2]!='none' else float(mx)+1 for _,m in v]
    print(x,'median',st.median(h),'mean(capped)',round(st.mean(h)),'fail',sum(a>float(mx) for a in h),'brown',sum(int(m[3]) for _,m in v if m),'nobutton%',round(100*st.mean(int(m[4])/int(m[5]) for _,m in v if m)),[f'{s}:{m[2] if m else "ERR"}' for s,m in v])
