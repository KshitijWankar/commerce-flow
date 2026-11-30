"""Attribute retained scanner findings to root packages and actual image layers."""
import argparse
import csv
import json
from collections import Counter
from pathlib import Path

parser=argparse.ArgumentParser()
parser.add_argument('evidence',type=Path)
parser.add_argument('output',type=Path)
args=parser.parse_args()
if args.output.exists():
    raise SystemExit('Preserve existing attribution evidence')
args.output.mkdir(parents=True)
manifest=json.loads((args.evidence/'image-manifest.json').read_text())
rows=[];images=[]
applications={'api','web','gateway','inventory','payments','notifications','operator'}
for image in manifest['Images']:
    service=image['Service']
    report=json.loads((args.evidence/(service+'-vulnerabilities.json')).read_text())
    sbom=json.loads((args.evidence/(service+'-sbom.cdx.json')).read_text())
    components={}
    for component in sbom.get('components',[]):
        properties={p['name']:p['value'] for p in component.get('properties',[])}
        components[(component.get('name'),component.get('version'))]=properties
    metadata=report['Metadata'];diffs=metadata['DiffIDs']
    history=[h for h in metadata['ImageConfig']['history'] if not h.get('empty_layer',False)]
    if len(history)!=len(diffs):
        raise SystemExit('Layer/history coverage mismatch: '+service)
    boundary=next((i for i,h in enumerate(history) if h.get('created_by','').startswith('WORKDIR /app')),len(diffs)) if service in applications else len(diffs)
    layers=[{'Index':i,'DiffId':diff,'CreatedBy':history[i].get('created_by',''),'Origin':'CommerceFlow Dockerfile' if i>=boundary else 'Vendor image'} for i,diff in enumerate(diffs)]
    current=[]
    for result in report.get('Results',[]):
        for finding in result.get('Vulnerabilities',[]):
            diff=finding.get('Layer',{}).get('DiffID')
            index=diffs.index(diff) if diff in diffs else None
            properties=components.get((finding['PkgName'],finding['InstalledVersion']),{})
            row={'Service':service,'Cve':finding['VulnerabilityID'],'Severity':finding['Severity'],'RootPackage':properties.get('aquasecurity:trivy:SrcName',finding['PkgName']),'Package':finding['PkgName'],'Installed':finding['InstalledVersion'],'AvailableFix':finding.get('FixedVersion',''),'Artifact':result.get('Target'),'Type':result.get('Type'),'LayerIndex':index,'LayerDiffId':diff,'LayerDigest':finding.get('Layer',{}).get('Digest'),'Origin':layers[index]['Origin'] if index is not None else 'Unresolved attribution','Source':finding.get('PrimaryURL')}
            rows.append(row);current.append(row)
    images.append({'Service':service,'Layers':layers,'Findings':len(current),'FindingOrigins':dict(Counter(r['Origin'] for r in current)),'RootPackages':dict(Counter(r['RootPackage'] for r in current)),'SbomComponents':len(sbom.get('components',[]))})
(args.output/'layers-and-packages.json').write_text(json.dumps({'Images':images,'Findings':rows},indent=2))
with (args.output/'findings.csv').open('w',newline='',encoding='utf-8') as stream:
    writer=csv.DictWriter(stream,fieldnames=list(rows[0]));writer.writeheader();writer.writerows(rows)
summary={'Images':len(images),'Findings':len(rows),'Origins':dict(Counter(r['Origin'] for r in rows)),'HighCriticalRootPackages':dict(Counter(r['RootPackage'] for r in rows if r['Severity'] in {'HIGH','CRITICAL'}))}
(args.output/'summary.json').write_text(json.dumps(summary,indent=2))
print(json.dumps(summary,indent=2))
