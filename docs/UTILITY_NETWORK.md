# Utility Network tools (`unet` toolset)

[← Back to the README](../README.md)

A utility network has hard preconditions. These were all hit while building a
real one, so the tools now either handle them or say plainly what is missing.

**Before you start:** the feature dataset's classes must be **Z- and M-enabled**
(`ERROR 160527` otherwise), and the utility network needs a service-territory
polygon.

```
1. pro_un_author(action="create", feature_dataset=..., name="WaterUtilityNetwork",
                 service_territory=...)
      -> ArcGIS auto-creates WaterDevice / WaterLine / WaterJunction /
         WaterAssembly / WaterSubnetLine and the Structure* classes.

2. pro_un_author(action="domain_network", utility_network=un, name="Water",
                 tier_definition="HIERARCHICAL", subnetwork_controller_type="SOURCE")

3. pro_un_author(action="tier", utility_network=un, domain_network="Water",
                 name="Distribution", rank=1, topology_type="MESH")
      -> A hierarchical network needs a tier GROUP and a SUBNETWORK FIELD; both
         are created for you. Two constraints ArcGIS enforces:
         * rank is per tier group, so with one tier per group rank is always 1;
         * every tier in the network must share the same topology type.

4. Asset groups are SUBTYPES on the UN classes, and asset types are coded values
   in ASSETTYPE. Create them with pro_subtypes(action="set") /
   pro_domain(action="create").
      -> enable_topology refuses until EVERY asset group of EVERY network class
         has an ASSETTYPE domain (ERROR 003077), and each domain must include
         the field's existing default value.

5. pro_un_author(action="rule", utility_network=un, rule_type="JUNCTION_EDGE_CONNECTIVITY",
                 from_class="WaterDevice", from_assetgroup="Valve", from_assettype="Gate",
                 to_class="WaterLine", to_assetgroup="Main", to_assettype="PVC")
      -> The topology will not enable with no rules at all (ERROR 002673).

6. pro_un_topology(un, action="enable")   then   pro_un_topology(un, action="validate")

7. Load features INSIDE an edit session (arcpy.da.Editor) — UN classes reject
   edits outside one.

8. Trace:
     pro_un_trace(un, action="add_locations", out_feature_class=out_fc)  # select start features first
     pro_un_trace(un, trace_type="CONNECTED", starting_points=out_fc,
                  result_types=["AGGREGATED_GEOMETRY"], out_lines=...)
      -> A trace REJECTS a plain feature-class copy of your start points
         (ERROR 001911); it needs the purpose-built locations table.
```

**Changing the schema?** Run `pro_un_topology(un, action="disable")` first — ArcGIS
refuses schema edits while the topology is enabled.
